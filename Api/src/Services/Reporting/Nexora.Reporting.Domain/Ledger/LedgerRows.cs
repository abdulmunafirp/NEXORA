using Nexora.BuildingBlocks.Domain;

namespace Nexora.Reporting.Domain.Ledger;

/// <summary>
/// One Engine GL row in the reporting store (ReportingProjections.md §1.3), keyed by the Engine's GL id. Written only by
/// the ledger consumer (<c>INSERT … ON CONFLICT DO NOTHING</c>) and the rebuild swap; never updated. Branch-scoped
/// (<see cref="IUnitScoped"/>): every query sees only the caller's branches.
/// </summary>
public sealed class LedgerLine : IUnitScoped
{
    private LedgerLine()
    {
    }

    public Guid GlEntryId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public Guid LedgerAccountId { get; private set; }
    public Guid PeriodId { get; private set; }
    public Guid YearId { get; private set; }
    public Guid JournalId { get; private set; }
    public string JournalNumber { get; private set; } = string.Empty;
    public string JournalType { get; private set; } = string.Empty;

    /// <summary>One of <see cref="JournalClasses"/>, decided once by <see cref="JournalClasses.Of"/>.</summary>
    public string JournalClass { get; private set; } = JournalClasses.Regular;
    public DateOnly PostingDate { get; private set; }
    public int LineNo { get; private set; }
    public Guid HeaderUnitId { get; private set; }
    public Guid? PartyId { get; private set; }
    public string? DocumentRef { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public Guid? ReversalOfJournalId { get; private set; }
    public string SourceModule { get; private set; } = string.Empty;
    public string? SourceDocumentType { get; private set; }
    public string? SourceDocumentId { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
    public Guid? PostedByUserId { get; private set; }

    // C5 (E-C5-2): journal header details, repeated on every row of the journal (registers group rows by journal).
    public string? Narration { get; private set; }
    public string? VoucherMode { get; private set; }
    public Guid? BankAccountId { get; private set; }
    public Guid? CounterBankAccountId { get; private set; }
    public string? InstrumentNo { get; private set; }
    public DateOnly? InstrumentDate { get; private set; }
    public string? Payee { get; private set; }
    public Guid? HeaderPartyId { get; private set; }
}

/// <summary>
/// Debit and credit totals per company, branch, account, period and journal class – always Σ of the stored
/// <see cref="LedgerLine"/>s for that key (written in the same transaction as the lines, rebuilt set-based by the swap).
/// </summary>
public sealed class PeriodBalance : IUnitScoped
{
    private PeriodBalance()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid LedgerAccountId { get; private set; }
    public Guid PeriodId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public string JournalClass { get; private set; } = JournalClasses.Regular;
    public Guid YearId { get; private set; }
    public decimal DebitTotal { get; private set; }
    public decimal CreditTotal { get; private set; }
}

/// <summary>The newest known state of an Engine open item; a change is applied only with a higher <see cref="Version"/>.</summary>
public sealed class ProjectedOpenItem : IUnitScoped
{
    private ProjectedOpenItem()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public Guid PartyId { get; private set; }
    public Guid LedgerAccountId { get; private set; }
    public Guid JournalId { get; private set; }
    public string JournalNumber { get; private set; } = string.Empty;
    public string Kind { get; private set; } = string.Empty;
    public string Side { get; private set; } = string.Empty;
    public string? DocumentRef { get; private set; }
    public DateOnly DocumentDate { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal OriginalAmount { get; private set; }
    public decimal OpenAmount { get; private set; }
    public string Status { get; private set; } = string.Empty;
    public int Version { get; private set; }
}

/// <summary>
/// C5 (E-C5-1, Z1): an Engine allocation between a debit and a credit open item – the history behind open amounts at a
/// past date. Dates are UTC calendar dates (Z4). Company-level (no branch; scoped through its open items in reports).
/// </summary>
public sealed class ProjectedAllocation : IOrganizationScoped
{
    private ProjectedAllocation()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid PartyId { get; private set; }
    public Guid DebitOpenItemId { get; private set; }
    public Guid CreditOpenItemId { get; private set; }
    public decimal Amount { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public Guid? JournalId { get; private set; }
    public DateOnly AllocatedOn { get; private set; }
    public DateOnly? ReversedOn { get; private set; }
    public int Version { get; private set; }
}
