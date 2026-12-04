using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>
/// The posting of one accounting event (AccountingEventMapping.md §1.4 steps 3–5): resolve the mapping, substitute the
/// roles (party control account, bank account's ledger account), check party and bank account, then post an Auto journal
/// at once in one transaction with the idempotency row. Business problems surface as <see cref="PostingFailure"/>
/// (nothing is written); a dependency outage stays a <see cref="DependencyUnavailableException"/> (retried).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AutoPostingPipeline(
    IEventMappingResolver resolver, IPartyRepository parties, IBankAccountRepository banks, AccountingOrganizationResolver organizations, IPeriodLookup periods,
    IPostingStore store, IPostingSettings settings, PostingRoutine routine, JournalWorkspace ws, IAutoPostingRepository repository, IIntegrationEventPublisher publisher)
{
    /// <summary>Posts the event; <paramref name="beforeSave"/> adds changes of the caller to the same transaction (e.g. the reprocessed exception).</summary>
    public async Task<(Guid JournalId, string Number)> PostAsync(AccountingEventPayload payload, Func<Guid, Task> beforeSave, CancellationToken cancellationToken)
    {
        EnsureValid(payload);
        ws.ActAs(AutoPostingOptions.SystemActor);
        var company = await organizations.FindAsync(payload.OrganizationId, cancellationToken);
        if (company is not { IsFinancialEntity: true, Active: true } || company.BaseCurrencyCode is null)
        {
            throw new PostingFailure(PostingReasons.PayloadInvalid, "The event's organisation is not an active company with a base currency.");
        }

        var lines = await LinesAsync(payload, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        try
        {
            var journal = await DraftAsync(payload, company.BaseCurrencyCode, lines, transaction, cancellationToken);
            var number = await routine.PostAsync(journal, transaction, config, ws, cancellationToken);
            await beforeSave(journal.Id);
            await publisher.PublishAsync(new AccountingPostingCompletedV1(payload.EventId, payload.Document.SourceDocumentId, journal.Id, number) { OrganizationId = company.Id, UserId = ws.Actor });
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (journal.Id, number);
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or DomainException)
        {
            throw Failure(ex);
        }
    }

    /// <summary>
    /// Organisation, document and non-negative amounts are required (first delivery and reprocess alike, so a stored
    /// invalid payload never reaches the database).
    /// </summary>
    private static void EnsureValid(AccountingEventPayload payload)
    {
        var d = payload.Document;
        if (payload.OrganizationId == Guid.Empty || d is null || d.OrganizationUnitId == Guid.Empty || string.IsNullOrWhiteSpace(d.SourceDocumentId) || string.IsNullOrWhiteSpace(d.DocumentNumber)
            || payload.Components.Values.Any(v => v < 0) || payload.Components.Values.All(v => v == 0))
        {
            throw new PostingFailure(PostingReasons.PayloadInvalid, "The event lacks its organisation, document or amounts (amounts must be zero or positive, at least one positive).");
        }
    }

    /// <summary>The Auto journal as a draft (lines are written while it is a draft), approved for the period of the document date.</summary>
    private async Task<Journal> DraftAsync(AccountingEventPayload payload, string currency, IReadOnlyList<JournalLineInput> lines, IPostingTransaction transaction, CancellationToken cancellationToken)
    {
        var d = payload.Document;
        var narration = string.IsNullOrWhiteSpace(d.Narration) ? $"{payload.EventCode} {d.DocumentNumber}" : d.Narration.Trim();
        var journal = Journal.CreateAuto(payload.OrganizationId, await ws.Repository.NextDraftNumberAsync(cancellationToken), currency, new JournalDraft(d.DocumentDate, d.OrganizationUnitId, narration, lines),
            d.SourceModule, d.SourceDocumentType, d.SourceDocumentId, payload.EventId);
        ws.Repository.Add(journal);
        ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
        await transaction.FlushAsync(cancellationToken);
        var period = await periods.GetPeriodForDateAsync(payload.OrganizationId, d.DocumentDate, cancellationToken)
            ?? throw new PostingFailure(PostingReasons.PeriodNotFound, $"No financial year covers {d.DocumentDate:yyyy-MM-dd}.");
        if (period.Status != "Open")
        {
            throw new PostingFailure(PostingReasons.PeriodNotOpen, $"The period {period.Name} is {period.Status}.");
        }

        ws.Repository.Add(journal.ApproveAuto(period.PeriodId, period.YearId, ws.Actor, ws.Now));
        return journal;
    }

    /// <summary>Resolved lines with roles substituted; party lines carry the party and the document reference / dates.</summary>
    private async Task<IReadOnlyList<JournalLineInput>> LinesAsync(AccountingEventPayload payload, CancellationToken cancellationToken)
    {
        var resolution = await resolver.ResolveAsync(payload, cancellationToken);
        if (!resolution.EventKnown || resolution.Problem is { Length: > 0 })
        {
            throw new PostingFailure(resolution.EventKnown ? resolution.Problem! : PostingReasons.PayloadInvalid, resolution.Message ?? "The event could not be resolved.");
        }

        var party = await PartyAsync(payload, resolution, cancellationToken);
        var bank = await BankLedgerAsync(payload, resolution, cancellationToken);
        return resolution.Lines.Select(l => Line(payload, l, party, bank)).ToList();
    }

    private static JournalLineInput Line(AccountingEventPayload payload, ResolvedEventLine line, Party? party, Guid? bankLedger)
    {
        if (line.AccountSource == "Fixed" && (!line.AccountActive || !line.AccountPostingAllowed))
        {
            throw new PostingFailure(line.AccountActive ? PostingReasons.AccountNotPostable : PostingReasons.AccountInactive, $"The mapped account of {line.Component} {line.Side} is {(line.AccountActive ? "not open for postings" : "inactive")}.");
        }

        var account = line.AccountRole switch
        {
            "PartyControl" => (payload.IsCustomerEvent ? party?.ReceivableAccountId : party?.PayableAccountId) ?? throw new PostingFailure(PostingReasons.PartyTypeMismatch, "The party has no control account for this event."),
            "BankAccount" => bankLedger ?? throw new PostingFailure(PostingReasons.BankAccountUnknown, "The event names no bank account."),
            _ => line.LedgerAccountId ?? throw new PostingFailure(PostingReasons.MappingMissing, $"The rule of {line.Component} {line.Side} has no account."),
        };
        var partyLine = line.AccountRole == "PartyControl" || line.ControlKind is ControlKinds.Receivable or ControlKinds.Payable;
        var d = payload.Document;
        return new JournalLineInput(account, d.OrganizationUnitId, line.Side == "Dr" ? line.Amount : 0, line.Side == "Cr" ? line.Amount : 0, $"{line.Component} {d.DocumentNumber}",
            partyLine ? party?.Id : null, partyLine ? d.DocumentNumber : null, partyLine ? d.DocumentDate : null, partyLine ? d.DueDate : null);
    }

    /// <summary>The event's party (exists, active, of the event's side) when a line needs it.</summary>
    private async Task<Party?> PartyAsync(AccountingEventPayload payload, EventResolution resolution, CancellationToken cancellationToken)
    {
        var needed = resolution.Lines.Any(l => l.AccountRole == "PartyControl" || l.ControlKind is ControlKinds.Receivable or ControlKinds.Payable);
        if (!needed)
        {
            return null;
        }

        var party = payload.Document.PartyId is { } id ? (await parties.GetManyAsync(payload.OrganizationId, [id], cancellationToken)).GetValueOrDefault(id) : null;
        if (party is null)
        {
            throw new PostingFailure(PostingReasons.PartyUnknown, "The event's customer / supplier is not known in this company.");
        }

        if (!party.Active)
        {
            throw new PostingFailure(PostingReasons.PartyInactive, $"Party {party.Code} is inactive.");
        }

        var expected = payload.IsCustomerEvent ? PartyTypes.Customer : PartyTypes.Supplier;
        return party.PartyType == expected || party.PartyType == PartyTypes.Both
            ? party
            : throw new PostingFailure(PostingReasons.PartyTypeMismatch, $"Party {party.Code} is a {party.PartyType}; the event needs a {expected}.");
    }

    private async Task<Guid?> BankLedgerAsync(AccountingEventPayload payload, EventResolution resolution, CancellationToken cancellationToken)
    {
        if (!resolution.Lines.Any(l => l.AccountRole == "BankAccount"))
        {
            return null;
        }

        var account = payload.Document.BankAccountId is { } id ? (await banks.GetManyAsync(payload.OrganizationId, [id], cancellationToken)).GetValueOrDefault(id) : null;
        return account is { Active: true } ? account.LedgerAccountId : throw new PostingFailure(PostingReasons.BankAccountUnknown, "The event's bank account is unknown or inactive.");
    }

    /// <summary>A rule refused inside the posting (accounts, period, party, balance) as a posting failure with the matching reason.</summary>
    private static PostingFailure Failure(Exception ex)
    {
        var code = ex switch
        {
            ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode,
            ConflictException c => c.Code,
            DomainException d => d.Code,
            _ => null,
        };
        var reason = code switch
        {
            PostingReasons.PeriodNotFound or PostingReasons.PeriodNotOpen or PostingReasons.JournalUnbalanced => code,
            JournalErrors.AccountInvalid => PostingReasons.AccountInactive,
            { } c when c.StartsWith("party.", StringComparison.Ordinal) || c.StartsWith("journal.party", StringComparison.Ordinal) => c.StartsWith("journal.", StringComparison.Ordinal) ? PostingReasons.PartyUnknown : c,
            _ => PostingReasons.PayloadInvalid,
        };
        return new PostingFailure(reason, ex.Message);
    }

    /// <summary>The repository of the pipeline's scope (idempotency rows of the same transaction).</summary>
    public IAutoPostingRepository Repository => repository;
}
