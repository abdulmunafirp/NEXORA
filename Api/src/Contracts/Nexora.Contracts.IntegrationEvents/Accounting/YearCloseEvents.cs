namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>
/// Command from Accounting Configuration to the Accounting Engine: close a financial year (YearEndClosing.md §1.2). It
/// carries everything the Engine needs to build the closing journal; the Engine never hardcodes the Retained Earnings
/// account.
/// </summary>
/// <param name="CloseRequestId">Idempotency key of this close (a re-close after a re-open has a new id).</param>
/// <param name="YearId">The year being closed.</param>
/// <param name="YearCode">Its code (<c>{FY}</c> numbering token).</param>
/// <param name="StartDate">First day of the year.</param>
/// <param name="EndDate">Last day of the year (date of the closing journal).</param>
/// <param name="PeriodIds">The twelve period ids of the year.</param>
/// <param name="LastPeriodId">The last period (SoftClosed; the closing journal posts into it).</param>
/// <param name="RetainedEarningsAccountId">The company's flagged Retained Earnings account.</param>
/// <param name="IncomeExpenseAccountIds">Every income and expense ledger account of the company (active or not).</param>
/// <param name="NextYearId">The year that opens with the snapshot.</param>
public sealed record YearCloseRequestedV1(
    Guid CloseRequestId,
    Guid YearId,
    string YearCode,
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<Guid> PeriodIds,
    Guid LastPeriodId,
    Guid RetainedEarningsAccountId,
    IReadOnlyList<Guid> IncomeExpenseAccountIds,
    Guid NextYearId) : IntegrationEvent;

/// <summary>The Engine posted the closing journal (or found nothing to close: <paramref name="JournalId"/> is null).</summary>
/// <param name="CloseRequestId">The request answered.</param>
/// <param name="YearId">The year.</param>
/// <param name="JournalId">The Closing journal, or null when every income / expense balance was zero.</param>
/// <param name="JournalNumber">Its number (<c>CL-…</c>), or null.</param>
/// <param name="NetResult">Profit (positive) or loss (negative) of the year in the base currency.</param>
public sealed record YearClosingPostedV1(Guid CloseRequestId, Guid YearId, Guid? JournalId, string? JournalNumber, decimal NetResult) : IntegrationEvent;

/// <summary>A business failure in the Engine (e.g. the Retained Earnings account cannot be posted to): the year returns to Open.</summary>
public sealed record YearClosingFailedV1(Guid CloseRequestId, Guid YearId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>Command to the Engine: re-open a closed year (YearEndClosing.md §1.4) – reverse its closing journal and supersede the snapshot.</summary>
/// <param name="ReopenRequestId">Idempotency key of this re-open.</param>
/// <param name="YearId">The year.</param>
/// <param name="EndDate">Last day of the year (date of the reversal).</param>
/// <param name="ClosingJournalId">The closing journal to reverse; null when the close posted none.</param>
public sealed record YearReopenRequestedV1(Guid ReopenRequestId, Guid YearId, DateOnly EndDate, Guid? ClosingJournalId) : IntegrationEvent;

/// <summary>The Engine reversed the closing journal (if any) and superseded the snapshot.</summary>
public sealed record YearReopenedV1(Guid ReopenRequestId, Guid YearId, Guid? ReversalJournalId, string? ReversalNumber) : IntegrationEvent;

/// <summary>A business failure while re-opening (e.g. the closing journal cannot be reversed): the year stays Closed.</summary>
public sealed record YearReopenFailedV1(Guid ReopenRequestId, Guid YearId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>Published by Accounting Configuration after every financial year status change (Open, Closing, Closed).</summary>
/// <param name="YearId">The year.</param>
/// <param name="Code">Its code.</param>
/// <param name="FromStatus">Previous status.</param>
/// <param name="ToStatus">New status.</param>
/// <param name="ClosingJournalId">The closing journal once Closed; null otherwise.</param>
public sealed record FinancialYearStatusChangedV1(Guid YearId, string Code, string FromStatus, string ToStatus, Guid? ClosingJournalId) : IntegrationEvent;
