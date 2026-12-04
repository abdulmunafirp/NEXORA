using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.YearClose;

namespace Nexora.AccountingEngine.Application.YearClose;

/// <summary>A net balance (debit − credit) of one account and branch.</summary>
public sealed record AccountUnitBalance(Guid LedgerAccountId, Guid OrganizationUnitId, decimal Net);

/// <summary>Persistence of the year-end saga (YearEndClosing.md §1.2–§1.4).</summary>
public interface IYearCloseRepository
{
    Task<YearCloseRequest?> GetRequestAsync(Guid requestId, CancellationToken cancellationToken);

    void Add(YearCloseRequest request);

    void Add(YearOpeningBalance balance);

    /// <summary>Net movements of the given accounts in the given periods, per account and branch (non-zero only).</summary>
    Task<IReadOnlyList<AccountUnitBalance>> PeriodBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> periodIds, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    /// <summary>Cumulative net balances of every account and branch up to <paramref name="asOf"/> (non-zero only).</summary>
    Task<IReadOnlyList<AccountUnitBalance>> CumulativeBalancesAsync(Guid organizationId, DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>The current (not superseded) opening snapshot of a year.</summary>
    Task<IReadOnlyList<YearOpeningBalance>> CurrentSnapshotAsync(Guid organizationId, Guid yearId, CancellationToken cancellationToken);

    /// <summary>The current snapshot rows written by the close of <paramref name="closedYearId"/> (tracked, for superseding).</summary>
    Task<IReadOnlyList<YearOpeningBalance>> SnapshotOfClosedYearAsync(Guid organizationId, Guid closedYearId, CancellationToken cancellationToken);
}

/// <summary>Reason codes of a failed close / re-open (sent to Accounting Configuration).</summary>
public static class YearCloseReasons
{
    public const string CompanyInvalid = "year.company_invalid";
    public const string PostingRefused = "year.posting_refused";
    public const string JournalNotReversible = "year.closing_journal_not_reversible";
}

/// <summary>A business failure of the saga: answered with a Failed event, nothing posted.</summary>
public sealed class YearCloseFailure(string reasonCode, string message) : Exception(message)
{
    public string ReasonCode { get; } = reasonCode;
}

/// <summary>
/// The lines of a closing journal (YearEndClosing.md §1.2 step 2): each income / expense balance reversed, and per branch
/// the net on the Retained Earnings account (profit → credit, loss → debit); zero amounts are skipped.
/// </summary>
public static class ClosingLines
{
    /// <returns>The lines and the net result (profit positive).</returns>
    public static (IReadOnlyList<JournalLineInput> Lines, decimal NetResult) Build(IReadOnlyList<AccountUnitBalance> balances, Guid retainedEarningsAccountId, string yearCode)
    {
        var lines = new List<JournalLineInput>();
        foreach (var unit in balances.Where(b => b.Net != 0).GroupBy(b => b.OrganizationUnitId).OrderBy(g => g.Key))
        {
            lines.AddRange(unit.OrderBy(b => b.LedgerAccountId).Select(b => Line(b.LedgerAccountId, unit.Key, -b.Net, $"Year-end close {yearCode}")));
            var net = unit.Sum(b => b.Net);
            if (net != 0)
            {
                lines.Add(Line(retainedEarningsAccountId, unit.Key, net, $"Result of {yearCode}"));
            }
        }

        return (lines, -balances.Sum(b => b.Net));
    }

    /// <summary>A line of <paramref name="net"/> (positive = debit, negative = credit).</summary>
    private static JournalLineInput Line(Guid account, Guid unit, decimal net, string description) =>
        new(account, unit, net > 0 ? net : 0, net < 0 ? -net : 0, description, IsGenerated: true);
}
