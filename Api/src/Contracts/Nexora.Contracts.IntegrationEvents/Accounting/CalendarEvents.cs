namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>Published by Accounting Configuration when a financial year is created with its twelve periods (FinancialPeriods.md §1.4).</summary>
/// <param name="YearId">The year.</param>
/// <param name="Code">Year code, e.g. <c>FY2026</c> (the <c>{FY}</c> numbering token).</param>
/// <param name="StartDate">First day.</param>
/// <param name="EndDate">Last day.</param>
public sealed record FinancialYearCreatedV1(Guid YearId, string Code, DateOnly StartDate, DateOnly EndDate) : IntegrationEvent;

/// <summary>Published by Accounting Configuration after every period status change (Future, Open, SoftClosed, Closed).</summary>
/// <param name="PeriodId">The period.</param>
/// <param name="YearId">Its year.</param>
/// <param name="Number">1-12.</param>
/// <param name="StartDate">First day.</param>
/// <param name="EndDate">Last day.</param>
/// <param name="FromStatus">Previous status.</param>
/// <param name="ToStatus">New status.</param>
/// <param name="Reason">Reason of a re-open; null otherwise.</param>
public sealed record FinancialPeriodStatusChangedV1(
    Guid PeriodId,
    Guid YearId,
    int Number,
    DateOnly StartDate,
    DateOnly EndDate,
    string FromStatus,
    string ToStatus,
    string? Reason) : IntegrationEvent;
