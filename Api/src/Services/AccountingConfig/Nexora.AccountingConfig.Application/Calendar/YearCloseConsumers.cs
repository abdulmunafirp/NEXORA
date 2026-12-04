using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Calendar;

/// <summary>
/// The Accounting Configuration side of the year-end saga (YearEndClosing.md §1.2 steps 5–6, §1.4 step 4). Messages have
/// no user: the data scope is off, the actor is <c>system:year-close</c>. An answer for a request that is no longer
/// running (duplicate or late delivery) is ignored.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class YearSaga(ICalendarRepository repository, IDataScope dataScope, TimeProvider timeProvider, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string Actor = "system:year-close";

    /// <summary>Runs <paramref name="apply"/> on the year when <paramref name="requestId"/> is its running request of <paramref name="kind"/>.</summary>
    public async Task AnswerAsync(Guid? organizationId, Guid yearId, Guid requestId, string kind, Func<FinancialYear, DateTimeOffset, Task> apply, CancellationToken cancellationToken)
    {
        using var system = dataScope.IgnoreDataScope("year-end saga answer from the Accounting Engine");
        using var actor = SystemActor.Enter(Actor);
        if (organizationId is not { } company)
        {
            return;
        }

        await using (await repository.LockCalendarAsync(company, cancellationToken))
        {
            var year = await repository.GetYearAsync(company, yearId, cancellationToken);
            if (year is null || !year.IsPending(requestId, kind))
            {
                return;
            }

            await apply(year, timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Moves the last period (SoftClosed ↔ Closed) with its history row and event.</summary>
    public async Task MoveLastPeriodAsync(FinancialYear year, string target, string? reason, DateTimeOffset at)
    {
        var change = year.LastPeriod.ChangeForYear(target, reason, at, Actor);
        repository.Add(change);
        await YearCloseRules.PublishPeriodAsync(year.LastPeriod, change, publisher);
    }

    public Task AnnounceAsync(FinancialYear year, string from, string action, string summary, string? reason, CancellationToken cancellationToken) =>
        YearCloseRules.AnnounceAsync(year, from, publisher, audit, action, summary, reason, cancellationToken);
}

public static class YearClosingPostedHandler
{
    public static Task Handle(YearClosingPostedV1 message, YearSaga saga, CancellationToken cancellationToken) =>
        saga.AnswerAsync(message.OrganizationId, message.YearId, message.CloseRequestId, YearRequestKinds.Close, async (year, at) =>
        {
            await saga.MoveLastPeriodAsync(year, PeriodStatuses.Closed, null, at);
            year.CompleteClose(message.JournalId, message.JournalNumber, at, YearSaga.Actor);
            var journal = message.JournalNumber ?? "no closing journal (all income and expense balances were zero)";
            await saga.AnnounceAsync(year, YearStatuses.Closing, "accounts.year.closed", $"Financial year {year.Code} closed: net result {message.NetResult:0.00}, {journal}.", null, cancellationToken);
        }, cancellationToken);
}

public static class YearClosingFailedHandler
{
    public static Task Handle(YearClosingFailedV1 message, YearSaga saga, CancellationToken cancellationToken) =>
        saga.AnswerAsync(message.OrganizationId, message.YearId, message.CloseRequestId, YearRequestKinds.Close, (year, _) =>
        {
            year.ReturnToOpen();
            return saga.AnnounceAsync(year, YearStatuses.Closing, "accounts.year.close-failed", $"Close of {year.Code} failed ({message.ReasonCode}): {message.Message}", message.ReasonCode, cancellationToken);
        }, cancellationToken);
}

public static class YearReopenedHandler
{
    public static Task Handle(YearReopenedV1 message, YearSaga saga, CancellationToken cancellationToken) =>
        saga.AnswerAsync(message.OrganizationId, message.YearId, message.ReopenRequestId, YearRequestKinds.Reopen, (year, _) =>
        {
            var reversal = message.ReversalNumber is { } number ? $"closing journal reversed by {number}" : "no closing journal to reverse";
            year.ReturnToOpen();
            return saga.AnnounceAsync(year, YearStatuses.Closing, "accounts.year.reopened", $"Financial year {year.Code} re-opened ({reversal}): {year.ReopenReason}", year.ReopenReason, cancellationToken);
        }, cancellationToken);
}

public static class YearReopenFailedHandler
{
    public static Task Handle(YearReopenFailedV1 message, YearSaga saga, CancellationToken cancellationToken) =>
        saga.AnswerAsync(message.OrganizationId, message.YearId, message.ReopenRequestId, YearRequestKinds.Reopen, async (year, at) =>
        {
            await saga.MoveLastPeriodAsync(year, PeriodStatuses.Closed, null, at);
            year.CancelReopen(at, YearSaga.Actor);
            await saga.AnnounceAsync(year, YearStatuses.Closing, "accounts.year.reopen-failed", $"Re-open of {year.Code} failed ({message.ReasonCode}): {message.Message}", message.ReasonCode, cancellationToken);
        }, cancellationToken);
}
