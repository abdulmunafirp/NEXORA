using Nexora.AccountingEngine.Application.Organizations;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.YearClose;

/// <summary>
/// Compares a year's opening snapshot with the trial balance as of the day before the year starts (YearEndClosing.md
/// §1.3 step 2, exit X3). The data scope applies to both sides alike.
/// </summary>
public sealed record GetOpeningCheck(Guid YearId);

/// <param name="AccountId">Ledger account.</param>
/// <param name="OrganizationUnitId">Branch (or the company).</param>
/// <param name="SnapshotNet">Net (debit − credit) in the snapshot; 0 when the snapshot has no row.</param>
/// <param name="TrialBalanceNet">Net in the trial balance as of the snapshot date.</param>
public sealed record OpeningDifferenceDto(Guid AccountId, Guid OrganizationUnitId, decimal SnapshotNet, decimal TrialBalanceNet);

/// <param name="YearId">The year that opens with the snapshot.</param>
/// <param name="AsOfDate">The closed year's last day.</param>
/// <param name="Rows">Snapshot rows compared.</param>
/// <param name="Matches">True when every account and branch agrees.</param>
/// <param name="Differences">The rows that disagree.</param>
public sealed record OpeningCheckDto(Guid YearId, DateOnly AsOfDate, int Rows, bool Matches, IReadOnlyList<OpeningDifferenceDto> Differences);

public static class GetOpeningCheckHandler
{
    public static async Task<OpeningCheckDto> Handle(GetOpeningCheck query, FinancialEntityGuard guard, IYearCloseRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var snapshot = await repository.CurrentSnapshotAsync(company.Id, query.YearId, cancellationToken);
        if (snapshot.Count == 0)
        {
            throw new NotFoundException("Opening snapshot", query.YearId);
        }

        var asOf = snapshot[0].AsOfDate;
        var expected = snapshot.GroupBy(r => (r.LedgerAccountId, r.OrganizationUnitId)).ToDictionary(g => g.Key, g => g.Sum(r => r.Net));
        var actual = (await repository.CumulativeBalancesAsync(company.Id, asOf, cancellationToken)).ToDictionary(b => (b.LedgerAccountId, b.OrganizationUnitId), b => b.Net);
        var differences = expected.Keys.Union(actual.Keys)
            .Select(k => new OpeningDifferenceDto(k.LedgerAccountId, k.OrganizationUnitId, expected.GetValueOrDefault(k), actual.GetValueOrDefault(k)))
            .Where(d => d.SnapshotNet != d.TrialBalanceNet)
            .ToList();
        return new OpeningCheckDto(query.YearId, asOf, snapshot.Count, differences.Count == 0, differences);
    }
}
