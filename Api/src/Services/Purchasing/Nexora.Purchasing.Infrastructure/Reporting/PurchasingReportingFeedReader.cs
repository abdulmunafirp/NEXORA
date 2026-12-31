using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Purchasing.Application.Reporting;
using Nexora.Purchasing.Infrastructure.Persistence;

namespace Nexora.Purchasing.Infrastructure.Reporting;

/// <summary>
/// Phase 4 C12a / C12b (OperationalReports.md §1.1, E-C12-3): the Purchasing reporting feed – posted supplier bills and purchase returns
/// (<c>PurchaseDocuments</c>) and (C12b) the karigar metal ledger rows per document (<c>KarigarEntries</c>), built by <see cref="PurchaseReportingSnapshots"/> exactly as the live events. Reads bypass the data-scope filter on
/// purpose: the gRPC frame admits service clients only and every statement filters by the requested company.
/// </summary>
/// <remarks>Public: Wolverine cannot reference internal types.</remarks>
public sealed class PurchasingReportingFeedReader(PurchasingDbContext context) : IReportingFeedReader
{
    private const string DocumentIds = """
        SELECT d.id AS "Value" FROM (
          SELECT id FROM purchasing.purchase_bills WHERE organization_id = @org AND status = 'Posted'
          UNION ALL
          SELECT id FROM purchasing.purchase_returns WHERE organization_id = @org AND status = 'Posted') d
        """;

    private const string DocumentPage = $"SELECT s.\"Value\" FROM ({DocumentIds}) s WHERE (@after IS NULL OR s.\"Value\" > @after) ORDER BY s.\"Value\" LIMIT @limit";

    private const string DocumentByIds = $"SELECT s.\"Value\" FROM ({DocumentIds}) s WHERE s.\"Value\" = ANY(@ids) ORDER BY s.\"Value\"";

    private const string Totals = """
        SELECT 'Bill|' || b.unit_id AS key, count(*) AS count, sum(b.taxable_amount) AS v1, sum(b.tax_amount) AS v2, sum(b.total_amount) AS v3
        FROM purchasing.purchase_bills b WHERE b.organization_id = @org AND b.status = 'Posted' GROUP BY b.unit_id
        UNION ALL
        SELECT 'Return|' || r.unit_id, count(*), sum(r.taxable_amount), sum(r.tax_amount), sum(r.total_amount)
        FROM purchasing.purchase_returns r WHERE r.organization_id = @org AND r.status = 'Posted' GROUP BY r.unit_id
        """;

    // C12b: karigar metal ledger documents (one record per document) and the balances per branch, karigar and metal (count = ledger rows).
    private const string KarigarPage = """
        SELECT s."Value" FROM (SELECT DISTINCT document_id AS "Value" FROM purchasing.karigar_metal_ledger WHERE organization_id = @org) s
        WHERE (@after IS NULL OR s."Value" > @after) ORDER BY s."Value" LIMIT @limit
        """;

    private const string KarigarByIds = """
        SELECT DISTINCT document_id AS "Value" FROM purchasing.karigar_metal_ledger WHERE organization_id = @org AND document_id = ANY(@ids) ORDER BY 1
        """;

    private const string KarigarTotals = """
        SELECT b.unit_id || '|' || b.party_id || '|' || b.metal_id AS key,
               (SELECT count(*) FROM purchasing.karigar_metal_ledger l WHERE l.organization_id = b.organization_id AND l.unit_id = b.unit_id
                  AND l.party_id = b.party_id AND l.metal_id = b.metal_id) AS count,
               b.fine_balance AS v1, b.owed_fine AS v2, b.owed_value AS v3
        FROM purchasing.karigar_metal_balances b WHERE b.organization_id = @org
        """;

    public IReadOnlyCollection<string> Kinds { get; } = [ReportingFeedKinds.PurchaseDocuments, ReportingFeedKinds.KarigarEntries];

    public async Task<IReadOnlyList<FeedRecordRow>> ListAsync(Guid organizationId, string kind, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var karigar = kind == ReportingFeedKinds.KarigarEntries;
        var ids = await context.Database.SqlQueryRaw<Guid>(karigar ? KarigarPage : DocumentPage, ReconciliationSql.Org(organizationId),
            ReconciliationSql.OptionalId("after", afterId), ReconciliationSql.Limit(limit)).ToListAsync(cancellationToken);
        return karigar ? await KarigarRecordsAsync(organizationId, ids, cancellationToken) : await RecordsAsync(organizationId, ids, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedRecordRow>> ListByIdsAsync(Guid organizationId, string kind, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var karigar = kind == ReportingFeedKinds.KarigarEntries;
        var known = await context.Database.SqlQueryRaw<Guid>(karigar ? KarigarByIds : DocumentByIds, ReconciliationSql.Org(organizationId), ReconciliationSql.Ids(ids))
            .ToListAsync(cancellationToken);
        return karigar ? await KarigarRecordsAsync(organizationId, known, cancellationToken) : await RecordsAsync(organizationId, known, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(Guid organizationId, string kind, CancellationToken cancellationToken)
    {
        var rows = await context.Database.SqlQueryRaw<PurchasingFeedTotalSql>(kind == ReportingFeedKinds.KarigarEntries ? KarigarTotals : Totals, ReconciliationSql.Org(organizationId))
            .ToListAsync(cancellationToken);
        return rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new FeedTotalRow(r.Key, r.Count, [r.V1, r.V2, r.V3])).ToList();
    }

    private async Task<IReadOnlyList<FeedRecordRow>> KarigarRecordsAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var entries = await context.KarigarLedger.IgnoreDataScope().AsNoTracking().Where(e => e.OrganizationId == organizationId && ids.Contains(e.DocumentId))
            .ToListAsync(cancellationToken);
        var records = entries.GroupBy(e => e.DocumentId).ToDictionary(g => g.Key, g => ReportingFeedJson.Write(PurchaseReportingSnapshots.ForKarigarEntries(g.ToList())));
        return ids.Where(records.ContainsKey).Select(id => new FeedRecordRow(id, records[id])).ToList();
    }

    private async Task<IReadOnlyList<FeedRecordRow>> RecordsAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var bills = await context.Bills.IgnoreDataScope().AsNoTracking().Include(b => b.Lines).AsSplitQuery()
            .Where(b => b.OrganizationId == organizationId && ids.Contains(b.Id)).ToListAsync(cancellationToken);
        var returns = await context.Returns.IgnoreDataScope().AsNoTracking().Include(r => r.Lines).AsSplitQuery()
            .Where(r => r.OrganizationId == organizationId && ids.Contains(r.Id)).ToListAsync(cancellationToken);
        var billIds = returns.Select(r => r.BillId).Distinct().ToList();
        var sources = await context.Bills.IgnoreDataScope().AsNoTracking().Include(b => b.Lines).AsSplitQuery()
            .Where(b => b.OrganizationId == organizationId && billIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var records = bills.ToDictionary(b => b.Id, b => ReportingFeedJson.Write(PurchaseReportingSnapshots.ForBill(b)));
        foreach (var document in returns)
        {
            records[document.Id] = ReportingFeedJson.Write(PurchaseReportingSnapshots.ForReturn(document, sources[document.BillId]));
        }

        return ids.Where(records.ContainsKey).Select(id => new FeedRecordRow(id, records[id])).ToList();
    }
}

/// <summary>One totals row of the Purchasing feed (column aliases match the snake_case property names).</summary>
public sealed class PurchasingFeedTotalSql
{
    public string Key { get; init; } = string.Empty;
    public long Count { get; init; }
    public decimal V1 { get; init; }
    public decimal V2 { get; init; }
    public decimal V3 { get; init; }
}
