using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.Journals;

public sealed record CreateJournal(JournalInput Journal);

public sealed record UpdateJournal(Guid Id, JournalInput Journal, uint RowVersion);

public sealed record SubmitJournal(Guid Id, uint RowVersion);

public sealed record CancelJournal(Guid Id, string? Reason, uint RowVersion);

public sealed record CopyJournal(Guid Id);

public sealed class CreateJournalValidator : AbstractValidator<CreateJournal>
{
    public CreateJournalValidator() => RuleFor(c => c.Journal).NotNull().SetValidator(new JournalInputValidator());
}

public sealed class UpdateJournalValidator : AbstractValidator<UpdateJournal>
{
    public UpdateJournalValidator() => RuleFor(c => c.Journal).NotNull().SetValidator(new JournalInputValidator());
}

public sealed class CancelJournalValidator : AbstractValidator<CancelJournal>
{
    public CancelJournalValidator() => RuleFor(c => c.Reason).MaximumLength(Journal.ReasonMaxLength);
}

/// <summary>The services every journal command needs.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JournalWorkspace(
    FinancialEntityGuard guard,
    IJournalRepository repository,
    IDataScope dataScope,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork)
{
    public FinancialEntityGuard Guard => guard;

    public IJournalRepository Repository => repository;

    public IDataScope DataScope => dataScope;

    public IAuditPublisher Audit => audit;

    public IUnitOfWork UnitOfWork => unitOfWork;

    private string? _actor;

    /// <summary>The user, or the system actor set by <see cref="ActAs"/> (automatic postings).</summary>
    public string Actor => _actor ?? currentUser.UserId ?? "system";

    /// <summary>Records changes as a system actor (e.g. <c>system:accounting-events</c>) instead of the current user.</summary>
    public void ActAs(string actor) => _actor = actor;

    public Guid? ActorId => Guid.TryParse(currentUser.UserId, out var id) ? id : null;

    public DateTimeOffset Now => timeProvider.GetUtcNow();
}

public static class CreateJournalHandler
{
    public static async Task<JournalDto> Handle(
        CreateJournal command, JournalWorkspace ws, IOptions<JournalOptions> options, IPartyRepository parties, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Journal;
        var unitId = input.OrganizationUnitId ?? company.Id;
        JournalRules.EnsureLineCount(input.Lines.Count, options.Value.MaxLines);
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, input.Units(unitId));
        await ControlAccountRules.EnsurePartiesExistAsync(company.Id, input.Lines.Select(l => l.PartyId), parties, cancellationToken);
        var journal = Journal.Create(company.Id, await ws.Repository.NextDraftNumberAsync(cancellationToken), JournalRules.BaseCurrency(company), input.ToDraft(unitId));
        ws.Repository.Add(journal);
        ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.created", journal, $"Journal {journal.DraftNumber} created.", null, JournalRules.Snapshot(journal)), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(journal, cancellationToken);
    }
}

public static class UpdateJournalHandler
{
    public static async Task<JournalDto> Handle(
        UpdateJournal command, JournalWorkspace ws, IOptions<JournalOptions> options, IPartyRepository parties, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (!journal.IsDraft)
        {
            throw new ConflictException(JournalErrors.NotEditable, $"Only drafts can be edited; this journal is {journal.Status}.");
        }

        if (journal.JournalType != JournalTypes.General)
        {
            throw new ConflictException(JournalErrors.NotEditable, $"This is a {journal.JournalType} journal; edit it on its own screen (vouchers, opening balances).");
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        var unitId = command.Journal.OrganizationUnitId ?? company.Id;
        JournalRules.EnsureLineCount(command.Journal.Lines.Count, options.Value.MaxLines);
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, command.Journal.Units(unitId));
        await ControlAccountRules.EnsurePartiesExistAsync(company.Id, command.Journal.Lines.Select(l => l.PartyId), parties, cancellationToken);
        var before = JournalRules.Snapshot(journal);
        journal.ReplaceDraft(command.Journal.ToDraft(unitId));
        var (previous, current) = AuditChanges.Diff(before, JournalRules.Snapshot(journal));
        if (current is { Count: > 0 })
        {
            await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.updated", journal, $"Journal {journal.DraftNumber} updated.", previous, current), cancellationToken);
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await reader.ReadAsync(journal, cancellationToken);
    }
}

public static class CancelJournalHandler
{
    public static async Task<JournalDto> Handle(CancelJournal command, JournalWorkspace ws, IIntegrationEventPublisher publisher, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (journal.Status is not (JournalStatuses.Draft or JournalStatuses.Approved))
        {
            throw new ConflictException(JournalErrors.NotCancellable, $"Only drafts and approved journals can be cancelled; this journal is {journal.Status}.");
        }

        if (journal.Status == JournalStatuses.Approved && string.IsNullOrWhiteSpace(command.Reason))
        {
            throw JournalErrors.Invalid(JournalErrors.ReasonRequired, "reason", "Cancelling an approved journal needs a reason.");
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        var change = journal.Cancel(command.Reason, ws.Actor, ws.Now);
        ws.Repository.Add(change);
        await publisher.PublishAsync(new JournalCancelledV1(journal.Id, change.FromStatus!, journal.CancelReason) { OrganizationId = company.Id });
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.cancelled", journal, $"Journal {journal.DraftNumber} cancelled.",
            new Dictionary<string, object?> { ["status"] = change.FromStatus }, new Dictionary<string, object?> { ["status"] = journal.Status, ["reason"] = journal.CancelReason }), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(journal, cancellationToken);
    }
}

public static class CopyJournalHandler
{
    public static async Task<JournalDto> Handle(CopyJournal command, JournalWorkspace ws, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var source = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, source.Lines.Select(l => l.OrganizationUnitId).Append(source.OrganizationUnitId));
        var copy = Journal.CopyFrom(source, await ws.Repository.NextDraftNumberAsync(cancellationToken), DateOnly.FromDateTime(ws.Now.UtcDateTime));
        ws.Repository.Add(copy);
        ws.Repository.Add(copy.Created(ws.Actor, ws.Now));
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.copied", copy, $"Journal {copy.DraftNumber} created as a copy of {source.Number ?? source.DraftNumber}.",
            null, new Dictionary<string, object?> { ["copiedFromJournalId"] = source.Id, ["lineCount"] = copy.Lines.Count }), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(copy, cancellationToken);
    }
}
