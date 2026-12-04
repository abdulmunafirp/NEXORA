using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.AutoPosting;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>
/// Reprocess of posting exceptions (AccountingEventMapping.md §1.5 step 2, exit X2): each item in its own scope and
/// transaction with the stored payload; success → <c>Reprocessed</c> with the journal, the idempotency row Posted; a new
/// failure keeps it <c>Open</c> with attempts + 1 and the latest reason.
/// </summary>
/// <remarks>
/// Public on purpose: Wolverine's generated handler code cannot reference internal types. A singleton without scoped
/// dependencies; the user is read in each item's scope (the request's HTTP context flows into it).
/// </remarks>
public sealed class ExceptionReprocessor(IServiceScopeFactory scopes, TimeProvider timeProvider)
{
    public async Task<ReprocessOutcome> ReprocessAsync(Guid organizationId, Guid id, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateConsumerScope();
        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var pipeline = scope.ServiceProvider.GetRequiredService<AutoPostingPipeline>();
        var exception = await pipeline.Repository.GetAsync(organizationId, id, cancellationToken);
        if (exception is not { IsOpen: true })
        {
            return new ReprocessOutcome(id, false, exception?.Status ?? "NotFound", "posting_exception.not_open", exception is null ? "The exception does not exist." : $"The exception is {exception.Status}.", null, null);
        }

        var payload = JsonSerializer.Deserialize<AccountingEventPayload>(exception.Payload, AccountingEventConsumer.Json)!;
        var by = currentUser.UserId ?? "system";
        try
        {
            var (journalId, number) = await pipeline.PostAsync(payload, async journalId =>
            {
                exception.Reprocessed(journalId, by, timeProvider.GetUtcNow());
                (await pipeline.Repository.GetProcessedAsync(payload.EventId, cancellationToken))?.MarkPosted(journalId, timeProvider.GetUtcNow());
                await scope.ServiceProvider.GetRequiredService<IAuditPublisher>().RecordAsync(ExceptionAudit.Entry("accounts.posting-exception.reprocessed", exception, $"{exception.EventCode} reprocessed."), cancellationToken);
            }, cancellationToken);
            return new ReprocessOutcome(id, true, ExceptionStatuses.Reprocessed, null, null, journalId, number);
        }
        catch (PostingFailure failure)
        {
            await FailedAgainAsync(organizationId, id, failure, cancellationToken);
            return new ReprocessOutcome(id, false, ExceptionStatuses.Open, failure.ReasonCode, failure.Message, null, null);
        }
    }

    /// <summary>In a fresh scope (the failed transaction's changes are discarded).</summary>
    private async Task FailedAgainAsync(Guid organizationId, Guid id, PostingFailure failure, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateConsumerScope();
        var exception = await scope.ServiceProvider.GetRequiredService<IAutoPostingRepository>().GetAsync(organizationId, id, cancellationToken);
        if (exception is not { IsOpen: true })
        {
            return;
        }

        exception.FailedAgain(failure.ReasonCode, failure.Message);
        await scope.ServiceProvider.GetRequiredService<IAuditPublisher>().RecordAsync(ExceptionAudit.Entry("accounts.posting-exception.reprocess-failed", exception, $"{exception.EventCode}: {failure.ReasonCode} again."), cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
    }
}

public static class ReprocessPostingExceptionsHandler
{
    public static async Task<IReadOnlyList<ReprocessOutcome>> Handle(ReprocessPostingExceptions command, FinancialEntityGuard guard, ExceptionReprocessor reprocessor, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var outcomes = new List<ReprocessOutcome>(command.Ids.Count);
        foreach (var id in command.Ids.Distinct())
        {
            outcomes.Add(await reprocessor.ReprocessAsync(company.Id, id, cancellationToken));
        }

        return outcomes;
    }
}

/// <summary>Discards an open exception with a reason; the source module receives <c>AccountingPostingFailedV1</c> (reason <c>discarded</c>).</summary>
public static class DiscardPostingExceptionHandler
{
    public static async Task<PostingExceptionDto> Handle(
        DiscardPostingException command, FinancialEntityGuard guard, IAutoPostingRepository repository, PostingExceptionReader reader, ICurrentUser currentUser, IIntegrationEventPublisher publisher,
        IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var exception = await repository.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Posting exception", command.Id);
        if (exception.RowVersion != command.RowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The exception was changed by someone else. Reload it and try again.");
        }

        if (!exception.IsOpen)
        {
            throw new ConflictException("posting_exception.not_open", $"The exception is {exception.Status}.");
        }

        exception.Discard(command.Reason, currentUser.UserId ?? "system", timeProvider.GetUtcNow());
        await publisher.PublishAsync(new AccountingPostingFailedV1(exception.SourceEventId, exception.SourceDocumentId, PostingReasons.Discarded, command.Reason.Trim()) { OrganizationId = company.Id, UserId = currentUser.UserId });
        await audit.RecordAsync(ExceptionAudit.Entry("accounts.posting-exception.discarded", exception, $"{exception.EventCode} discarded: {command.Reason.Trim()}",
            new Dictionary<string, object?> { ["reason"] = command.Reason.Trim(), ["status"] = exception.Status, ["sourceEventId"] = exception.SourceEventId }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await reader.ToDtosAsync(company.Id, [exception], cancellationToken))[0];
    }
}

/// <summary>DTOs of posting exceptions (branch codes, journal numbers, user names).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PostingExceptionReader(IUnitDirectory units, IJournalRepository journals, IUserNameResolver users)
{
    public async Task<IReadOnlyList<PostingExceptionDto>> ToDtosAsync(Guid organizationId, IReadOnlyList<PostingException> items, CancellationToken cancellationToken)
    {
        var unitNames = await units.NamesAsync(items.Select(i => i.OrganizationUnitId).Distinct().ToList(), cancellationToken);
        var people = await users.ResolveAsync(organizationId, items.Select(i => i.ResolvedBy), cancellationToken);
        var numbers = new Dictionary<Guid, string?>();
        foreach (var journalId in items.Where(i => i.JournalId is not null).Select(i => i.JournalId!.Value).Distinct())
        {
            numbers[journalId] = (await journals.GetAsync(organizationId, journalId, cancellationToken))?.Number;
        }

        return items.Select(i => new PostingExceptionDto(i.Id, i.OrganizationUnitId, unitNames.TryGetValue(i.OrganizationUnitId, out var u) ? u.Code : null, i.SourceEventId, i.EventCode, i.SourceDocumentId,
            i.DocumentDate, i.Payload, i.ReasonCode, i.Message, i.Attempts, i.Status, i.JournalId, i.JournalId is { } j ? numbers.GetValueOrDefault(j) : null, i.CreatedAt, i.ResolvedAt,
            people.NameOf(i.ResolvedBy), i.DiscardReason, i.RowVersion)).ToList();
    }
}

public static class SearchPostingExceptionsHandler
{
    public static async Task<PagedResult<PostingExceptionDto>> Handle(SearchPostingExceptions query, FinancialEntityGuard guard, IAutoPostingRepository repository, PostingExceptionReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await repository.SearchAsync(new ExceptionSearch(company.Id, query.Status, query.EventCode, query.Reason, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<PostingExceptionDto>(await reader.ToDtosAsync(company.Id, page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

public static class GetPostingExceptionHandler
{
    public static async Task<PostingExceptionDto> Handle(GetPostingException query, FinancialEntityGuard guard, IAutoPostingRepository repository, PostingExceptionReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var exception = await repository.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Posting exception", query.Id);
        return (await reader.ToDtosAsync(company.Id, [exception], cancellationToken))[0];
    }
}

/// <summary>Differences between processed events, Auto journals and open exceptions of the caller's company (default: the last 30 days).</summary>
public static class GetPostingReconciliationHandler
{
    public static async Task<IReadOnlyList<ReconciliationFinding>> Handle(
        GetPostingReconciliation query, FinancialEntityGuard guard, IAutoPostingRepository repository, Microsoft.Extensions.Options.IOptions<AutoPostingOptions> options, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var to = query.To ?? DateOnly.FromDateTime(now.UtcDateTime);
        var from = query.From ?? to.AddDays(-30);
        return await repository.ReconcileAsync(company.Id, from, to, now.AddHours(-options.Value.ExceptionAgeWarningHours), cancellationToken);
    }
}
