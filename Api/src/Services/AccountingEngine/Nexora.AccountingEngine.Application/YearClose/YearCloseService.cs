using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.AccountingEngine.Application.AutoPosting;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.YearClose;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.YearClose;

/// <summary>
/// The Engine side of the year-end saga (YearEndClosing.md §1.2–§1.4). Each request runs in its own consumer scope with
/// the data scope off and the actor <c>system:year-close</c>; it is idempotent by its request id. A business failure is
/// answered with a Failed event (nothing posted); an outage is rethrown so Wolverine retries.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types. A singleton without scoped dependencies.</remarks>
public sealed partial class YearCloseService(IServiceScopeFactory scopes, ILogger<YearCloseService> logger)
{
    public const string Actor = "system:year-close";

    public Task CloseAsync(YearCloseRequestedV1 request, CancellationToken cancellationToken) =>
        RunAsync(request.CloseRequestId, YearRequestOutcomes.Close, request.OrganizationId, request.YearId,
            (services, ct) => services.GetRequiredService<YearClosing>().CloseAsync(request, ct),
            (reason, message) => new YearClosingFailedV1(request.CloseRequestId, request.YearId, reason, message), cancellationToken);

    public Task ReopenAsync(YearReopenRequestedV1 request, CancellationToken cancellationToken) =>
        RunAsync(request.ReopenRequestId, YearRequestOutcomes.Reopen, request.OrganizationId, request.YearId,
            (services, ct) => services.GetRequiredService<YearClosing>().ReopenAsync(request, ct),
            (reason, message) => new YearReopenFailedV1(request.ReopenRequestId, request.YearId, reason, message), cancellationToken);

    private async Task RunAsync(
        Guid requestId, string kind, Guid? organizationId, Guid yearId, Func<IServiceProvider, CancellationToken, Task> work, Func<string, string, IntegrationEvent> failed, CancellationToken cancellationToken)
    {
        using var actor = SystemActor.Enter(Actor);
        await using var scope = scopes.CreateConsumerScope();
        using var system = scope.ServiceProvider.GetRequiredService<IDataScope>().IgnoreDataScope("year-end saga: no user; the request names the company");
        if (organizationId is not { } company || await scope.ServiceProvider.GetRequiredService<IYearCloseRepository>().GetRequestAsync(requestId, cancellationToken) is not null)
        {
            LogIgnored(logger, kind, requestId);
            return;
        }

        try
        {
            await work(scope.ServiceProvider, cancellationToken);
        }
        catch (Exception ex) when (ex is YearCloseFailure or ValidationException or ConflictException or DomainException)
        {
            var reason = ex is YearCloseFailure f ? f.ReasonCode : YearCloseReasons.PostingRefused;
            await RecordFailureAsync(requestId, kind, company, yearId, reason, ex.Message, failed(reason, ex.Message), cancellationToken);
        }
    }

    /// <summary>In a fresh scope (the failed transaction's changes are discarded): the Failed row and the Failed event.</summary>
    private async Task RecordFailureAsync(Guid requestId, string kind, Guid company, Guid yearId, string reason, string message, IntegrationEvent answer, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateConsumerScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IYearCloseRepository>().Add(YearCloseRequest.Failed(requestId, company, yearId, kind, reason, message, DateTimeOffset.UtcNow));
        await services.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(answer with { OrganizationId = company, UserId = Actor });
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        LogFailed(logger, kind, requestId, reason, message);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Year {Kind} request {RequestId} already processed or without company; ignored.")]
    private static partial void LogIgnored(ILogger logger, string kind, Guid requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Year {Kind} request {RequestId} failed: {Reason} {Message}")]
    private static partial void LogFailed(ILogger logger, string kind, Guid requestId, string reason, string message);
}

/// <summary>Posting part of the saga in one consumer scope: closing journal + snapshot, or reversal + superseded snapshot.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class YearClosing(
    IYearCloseRepository repository, AccountingOrganizationResolver organizations, IPostingStore store, IPostingSettings settings, IPeriodLookup periods,
    PostingRoutine routine, JournalWorkspace ws, IIntegrationEventPublisher publisher)
{
    public async Task CloseAsync(YearCloseRequestedV1 request, CancellationToken cancellationToken)
    {
        var company = request.OrganizationId!.Value;
        ws.ActAs(YearCloseService.Actor);
        var currency = await CurrencyAsync(company, cancellationToken);
        var balances = await repository.PeriodBalancesAsync(company, request.PeriodIds, request.IncomeExpenseAccountIds, cancellationToken);
        var (lines, net) = ClosingLines.Build(balances, request.RetainedEarningsAccountId, request.YearCode);
        var config = await settings.GetAsync(company, cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        (Guid Id, string Number)? journal = lines.Count == 0 ? null : await PostClosingAsync(request, currency, lines, transaction, config, cancellationToken);
        await SnapshotAsync(request, cancellationToken);
        repository.Add(YearCloseRequest.Posted(request.CloseRequestId, company, request.YearId, YearRequestOutcomes.Close, journal?.Id, journal?.Number, net, ws.Now));
        await publisher.PublishAsync(new YearClosingPostedV1(request.CloseRequestId, request.YearId, journal?.Id, journal?.Number, net) { OrganizationId = company, UserId = ws.Actor });
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ReopenAsync(YearReopenRequestedV1 request, CancellationToken cancellationToken)
    {
        var company = request.OrganizationId!.Value;
        ws.ActAs(YearCloseService.Actor);
        var config = await settings.GetAsync(company, cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        (Guid Id, string Number)? reversal = request.ClosingJournalId is { } id ? await ReverseClosingAsync(company, id, request.EndDate, transaction, config, cancellationToken) : null;
        foreach (var row in await repository.SnapshotOfClosedYearAsync(company, request.YearId, cancellationToken))
        {
            row.Supersede(ws.Now);
        }

        repository.Add(YearCloseRequest.Posted(request.ReopenRequestId, company, request.YearId, YearRequestOutcomes.Reopen, reversal?.Id, reversal?.Number, 0, ws.Now));
        await publisher.PublishAsync(new YearReopenedV1(request.ReopenRequestId, request.YearId, reversal?.Id, reversal?.Number) { OrganizationId = company, UserId = ws.Actor });
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<string> CurrencyAsync(Guid company, CancellationToken cancellationToken)
    {
        var organization = await organizations.FindAsync(company, cancellationToken);
        return organization is { IsFinancialEntity: true, BaseCurrencyCode: { } currency }
            ? currency
            : throw new YearCloseFailure(YearCloseReasons.CompanyInvalid, "The request's organisation is not a company with a base currency.");
    }

    /// <summary>The Closing journal, written as a draft (lines only while a draft), approved by the system and posted into the last period.</summary>
    private async Task<(Guid, string)> PostClosingAsync(YearCloseRequestedV1 request, string currency, IReadOnlyList<JournalLineInput> lines, IPostingTransaction transaction, PostingSettings config, CancellationToken cancellationToken)
    {
        var company = request.OrganizationId!.Value;
        var draft = new JournalDraft(request.EndDate, company, $"Year-end close {request.YearCode}", lines);
        var journal = Journal.CreateClosing(company, await ws.Repository.NextDraftNumberAsync(cancellationToken), currency, draft, request.CloseRequestId);
        ws.Repository.Add(journal);
        ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
        await transaction.FlushAsync(cancellationToken);
        ws.Repository.Add(journal.ApproveAuto(request.LastPeriodId, request.YearId, ws.Actor, ws.Now));
        var number = await routine.PostAsync(journal, transaction, config, ws, cancellationToken, yearEnd: true);
        return (journal.Id, number);
    }

    /// <summary>
    /// Balance-sheet balances at the year's end as the next year's opening snapshot. The closing journal's balances are
    /// already written (posting SQL in the same transaction), so P&amp;L accounts read zero; they are left out anyway.
    /// </summary>
    private async Task SnapshotAsync(YearCloseRequestedV1 request, CancellationToken cancellationToken)
    {
        var company = request.OrganizationId!.Value;
        var pl = request.IncomeExpenseAccountIds.ToHashSet();
        foreach (var balance in (await repository.CumulativeBalancesAsync(company, request.EndDate, cancellationToken)).Where(b => !pl.Contains(b.LedgerAccountId)))
        {
            repository.Add(YearOpeningBalance.Create(company, request.NextYearId, request.YearId, request.EndDate, balance.LedgerAccountId, balance.OrganizationUnitId, balance.Net, ws.Actor, ws.Now));
        }
    }

    /// <summary>The reversal of the closing journal, dated on the year's last day in the SoftClosed last period (PostingEngine.md §1.4).</summary>
    private async Task<(Guid, string)> ReverseClosingAsync(Guid company, Guid journalId, DateOnly date, IPostingTransaction transaction, PostingSettings config, CancellationToken cancellationToken)
    {
        if (!await transaction.LockJournalAsync(company, journalId, cancellationToken) || await ws.Repository.GetAsync(company, journalId, cancellationToken) is not { JournalType: JournalTypes.Closing, IsReversible: true } original)
        {
            throw new YearCloseFailure(YearCloseReasons.JournalNotReversible, "The closing journal does not exist or is already reversed.");
        }

        var period = await periods.GetPeriodForDateAsync(company, date, cancellationToken) ?? throw new YearCloseFailure(YearCloseReasons.PostingRefused, $"No period covers {date:yyyy-MM-dd}.");
        var reversal = Journal.CreateReversal(original, await ws.Repository.NextDraftNumberAsync(cancellationToken), date, $"Re-open: reversal of {original.Number}");
        ws.Repository.Add(reversal);
        ws.Repository.Add(reversal.Created(ws.Actor, ws.Now));
        await transaction.FlushAsync(cancellationToken);
        ws.Repository.Add(reversal.ApproveReversal(period.PeriodId, period.YearId, ws.Actor, null, ws.Now));
        var number = await routine.PostAsync(reversal, transaction, config, ws, cancellationToken, yearEnd: true);
        ws.Repository.Add(original.MarkReversed(reversal.Id, number, ws.Actor, ws.Now));
        await publisher.PublishAsync(new JournalReversedV1(original.Id, original.Number!, reversal.Id, number, date) { OrganizationId = company, UserId = ws.Actor });
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.reversed", original, $"Closing journal {original.Number} reversed by {number} (year re-opened)."), cancellationToken);
        return (reversal.Id, number);
    }
}

public static class YearCloseRequestedHandler
{
    public static Task Handle(YearCloseRequestedV1 message, YearCloseService service, CancellationToken cancellationToken) => service.CloseAsync(message, cancellationToken);
}

public static class YearReopenRequestedHandler
{
    public static Task Handle(YearReopenRequestedV1 message, YearCloseService service, CancellationToken cancellationToken) => service.ReopenAsync(message, cancellationToken);
}
