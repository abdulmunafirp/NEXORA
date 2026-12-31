using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Sales.Application.Reporting;
using Nexora.Sales.Infrastructure.Persistence;

namespace Nexora.Sales.Infrastructure.Reporting;

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.1, E-C12-2): the Sales reporting feed – posted invoices and returns (<c>SalesDocuments</c>) and
/// confirmed orders (<c>SalesOrders</c>), built by <see cref="SalesReportingSnapshots"/> exactly as the live events. Reads bypass the data-scope
/// filter on purpose: the gRPC frame admits service clients only and every statement filters by the requested company.
/// </summary>
/// <remarks>Public: Wolverine cannot reference internal types.</remarks>
public sealed class SalesReportingFeedReader(SalesDbContext context) : IReportingFeedReader
{
    private const string DocumentIds = """
        SELECT d.id AS "Value" FROM (
          SELECT id FROM sales.sales_invoices WHERE organization_id = @org AND status = 'Posted'
          UNION ALL
          SELECT id FROM sales.sales_returns WHERE organization_id = @org AND status = 'Posted') d
        """;

    private const string OrderIds = """SELECT o.id AS "Value" FROM sales.sales_orders o WHERE o.organization_id = @org AND o.confirmed_at IS NOT NULL""";

    private const string Page = " s WHERE (@after IS NULL OR s.\"Value\" > @after) ORDER BY s.\"Value\" LIMIT @limit";

    private const string ByIds = " s WHERE s.\"Value\" = ANY(@ids) ORDER BY s.\"Value\"";

    private const string DocumentPage = $"SELECT s.\"Value\" FROM ({DocumentIds}){Page}";

    private const string OrderPage = $"SELECT s.\"Value\" FROM ({OrderIds}){Page}";

    private const string DocumentByIds = $"SELECT s.\"Value\" FROM ({DocumentIds}){ByIds}";

    private const string OrderByIds = $"SELECT s.\"Value\" FROM ({OrderIds}){ByIds}";

    public IReadOnlyCollection<string> Kinds { get; } = [ReportingFeedKinds.SalesDocuments, ReportingFeedKinds.SalesOrders];

    public async Task<IReadOnlyList<FeedRecordRow>> ListAsync(Guid organizationId, string kind, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var ids = await context.Database.SqlQueryRaw<Guid>(kind == ReportingFeedKinds.SalesOrders ? OrderPage : DocumentPage, ReconciliationSql.Org(organizationId), ReconciliationSql.OptionalId("after", afterId), ReconciliationSql.Limit(limit))
            .ToListAsync(cancellationToken);
        return await RecordsAsync(organizationId, kind, ids, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedRecordRow>> ListByIdsAsync(Guid organizationId, string kind, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var known = await context.Database.SqlQueryRaw<Guid>(kind == ReportingFeedKinds.SalesOrders ? OrderByIds : DocumentByIds, ReconciliationSql.Org(organizationId), ReconciliationSql.Ids(ids)).ToListAsync(cancellationToken);
        return await RecordsAsync(organizationId, kind, known, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(Guid organizationId, string kind, CancellationToken cancellationToken)
    {
        var sql = kind == ReportingFeedKinds.SalesOrders
            ? """
              SELECT o.status || '|' || o.unit_id AS key, count(*) AS count, COALESCE(sum(o.advance_held), 0) AS v1, COALESCE(sum(o.snapshot_version), 0)::numeric AS v2, 0::numeric AS v3
              FROM sales.sales_orders o WHERE o.organization_id = @org AND o.confirmed_at IS NOT NULL GROUP BY o.status, o.unit_id
              """
            : """
              SELECT 'Invoice|' || i.unit_id AS key, count(*) AS count, sum(i.taxable) AS v1, sum(i.cgst + i.sgst + i.utgst + i.igst + i.cess) AS v2, sum(i.total) AS v3
              FROM sales.sales_invoices i WHERE i.organization_id = @org AND i.status = 'Posted' GROUP BY i.unit_id
              UNION ALL
              SELECT 'Return|' || r.unit_id, count(*), sum(r.taxable), sum(r.cgst + r.sgst + r.utgst + r.igst + r.cess), sum(r.total)
              FROM sales.sales_returns r WHERE r.organization_id = @org AND r.status = 'Posted' GROUP BY r.unit_id
              """;
        var rows = await context.Database.SqlQueryRaw<FeedTotalSql>(sql, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);
        return rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new FeedTotalRow(r.Key, r.Count, [r.V1, r.V2, r.V3])).ToList();
    }

    private async Task<IReadOnlyList<FeedRecordRow>> RecordsAsync(Guid organizationId, string kind, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var records = kind == ReportingFeedKinds.SalesOrders
            ? await OrdersAsync(organizationId, ids, cancellationToken)
            : await DocumentsAsync(organizationId, ids, cancellationToken);
        return ids.Where(records.ContainsKey).Select(id => new FeedRecordRow(id, records[id])).ToList();
    }

    private async Task<Dictionary<Guid, string>> OrdersAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var orders = await context.Orders.IgnoreDataScope().AsNoTracking().Include(o => o.Lines).Include(o => o.RateLocks).AsSplitQuery()
            .Where(o => o.OrganizationId == organizationId && ids.Contains(o.Id)).ToListAsync(cancellationToken);
        return orders.ToDictionary(o => o.Id, o => ReportingFeedJson.Write(SalesReportingSnapshots.ForOrder(o)));
    }

    private async Task<Dictionary<Guid, string>> DocumentsAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var invoices = await context.Invoices.IgnoreDataScope().AsNoTracking().Include(i => i.Lines).Include(i => i.Tenders).AsSplitQuery()
            .Where(i => i.OrganizationId == organizationId && ids.Contains(i.Id)).ToListAsync(cancellationToken);
        var returns = await context.Returns.IgnoreDataScope().AsNoTracking().Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery()
            .Where(r => r.OrganizationId == organizationId && ids.Contains(r.Id)).ToListAsync(cancellationToken);
        var sourceIds = returns.Select(r => r.InvoiceId).Distinct().ToList();
        var sources = await context.Invoices.IgnoreDataScope().AsNoTracking().Include(i => i.Lines).AsSplitQuery()
            .Where(i => i.OrganizationId == organizationId && sourceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, cancellationToken);
        var result = invoices.ToDictionary(i => i.Id, i => ReportingFeedJson.Write(SalesReportingSnapshots.ForInvoice(i)));
        foreach (var document in returns)
        {
            result[document.Id] = ReportingFeedJson.Write(SalesReportingSnapshots.ForReturn(document, sources[document.InvoiceId]));
        }

        return result;
    }
}

/// <summary>One totals row of the Sales feed (column aliases match the snake_case property names).</summary>
public sealed class FeedTotalSql
{
    public string Key { get; init; } = string.Empty;
    public long Count { get; init; }
    public decimal V1 { get; init; }
    public decimal V2 { get; init; }
    public decimal V3 { get; init; }
}
