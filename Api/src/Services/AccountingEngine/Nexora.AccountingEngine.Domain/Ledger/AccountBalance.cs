using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Ledger;

/// <summary>
/// Derived totals per company, account, period and branch (table <c>account_balances</c>, PostingEngine.md §1.3). Written
/// only by the posting SQL; read here for the general ledger opening and the trial balance. Scoped by company and branch,
/// so the data-scope filters apply to every read.
/// </summary>
public sealed class AccountBalance : IUnitScoped
{
    private AccountBalance()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid LedgerAccountId { get; private set; }

    public Guid PeriodId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid YearId { get; private set; }

    public DateOnly PeriodStartDate { get; private set; }

    public DateOnly PeriodEndDate { get; private set; }

    public decimal DebitTotal { get; private set; }

    public decimal CreditTotal { get; private set; }

    public DateTimeOffset LastPostedAt { get; private set; }
}
