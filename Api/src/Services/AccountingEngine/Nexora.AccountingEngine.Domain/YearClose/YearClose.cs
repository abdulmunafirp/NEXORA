using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.YearClose;

/// <summary>Kinds and outcomes of year-end requests (table <c>year_close_requests</c>).</summary>
public static class YearRequestOutcomes
{
    public const string Close = "Close";
    public const string Reopen = "Reopen";
    public const string Posted = "Posted";
    public const string Failed = "Failed";
}

/// <summary>
/// One processed year-end request (YearEndClosing.md §1.2, §1.4): the saga's idempotency row, append-only. A redelivered
/// request finds its row and is answered again without posting twice.
/// </summary>
public sealed class YearCloseRequest
{
    private YearCloseRequest()
    {
    }

    public Guid RequestId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid YearId { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public string Outcome { get; private set; } = string.Empty;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public decimal NetResult { get; private set; }

    public string? ReasonCode { get; private set; }

    public string? Message { get; private set; }

    public DateTimeOffset ProcessedAt { get; private set; }

    public static YearCloseRequest Posted(Guid requestId, Guid organizationId, Guid yearId, string kind, Guid? journalId, string? number, decimal net, DateTimeOffset at) => new()
    {
        RequestId = requestId, OrganizationId = organizationId, YearId = yearId, Kind = kind, Outcome = YearRequestOutcomes.Posted,
        JournalId = journalId, JournalNumber = number, NetResult = net, ProcessedAt = at,
    };

    public static YearCloseRequest Failed(Guid requestId, Guid organizationId, Guid yearId, string kind, string reasonCode, string message, DateTimeOffset at) => new()
    {
        RequestId = requestId, OrganizationId = organizationId, YearId = yearId, Kind = kind, Outcome = YearRequestOutcomes.Failed,
        ReasonCode = reasonCode, Message = message.Length > 500 ? message[..500] : message, ProcessedAt = at,
    };
}

/// <summary>
/// The opening snapshot of a year (YearEndClosing.md §1.3, P2B-Q12): balance-sheet balances per account and branch at the
/// closed year's end, for verification only (the trial balance stays cumulative). Superseded when the closed year is
/// re-opened; never deleted.
/// </summary>
public sealed class YearOpeningBalance : IUnitScoped
{
    private YearOpeningBalance()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>The year that opens with these balances.</summary>
    public Guid YearId { get; private set; }

    /// <summary>The year whose close wrote them.</summary>
    public Guid ClosedYearId { get; private set; }

    /// <summary>The closed year's last day (the balances are cumulative up to it).</summary>
    public DateOnly AsOfDate { get; private set; }

    public Guid LedgerAccountId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    public DateTimeOffset? SupersededAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    /// <summary>A row for a non-zero net balance (debit when positive, credit when negative).</summary>
    public static YearOpeningBalance Create(Guid organizationId, Guid yearId, Guid closedYearId, DateOnly asOf, Guid accountId, Guid unitId, decimal net, string by, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(), OrganizationId = organizationId, YearId = yearId, ClosedYearId = closedYearId, AsOfDate = asOf,
        LedgerAccountId = accountId, OrganizationUnitId = unitId, Debit = net > 0 ? net : 0, Credit = net < 0 ? -net : 0, CreatedAt = at, CreatedBy = by,
    };

    public decimal Net => Debit - Credit;

    public void Supersede(DateTimeOffset at) => SupersededAt ??= at;
}
