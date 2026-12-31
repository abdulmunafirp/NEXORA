using System.Data.Common;
using NpgsqlTypes;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// The on-hand arithmetic of the C12b stock reports (OperationalReports.md §2.5, R18): every movement is split into its legs – into the
/// <c>to</c> location (+) and out of the <c>from</c> location (−); a leg belongs to its location's branch. On-hand per piece / lot and
/// location is the sum of its legs; value is the moved cost, except for <c>Average</c> lots: fine weight × the metal's pool rate as of the
/// date (Σ cost / Σ fine of the metal's Average legs), rounded to 2 decimals per lot – Inventory's <i>Stock → Summary</i> rule.
/// </summary>
internal static class StockOnHandSql
{
    public const string OnHandCte = """
        WITH legs AS (
          SELECT COALESCE(m.piece_id, m.lot_id, m.movement_id) AS item, (m.piece_id IS NOT NULL) AS is_piece, x.location_id, COALESCE(loc.unit_id, m.unit_id) AS unit_id,
                 x.sg, m.metal_id, m.category_id, m.purity_id, m.valuation_method, m.pieces, m.gross_weight, m.net_weight, m.fine_weight, m.cost_value
          FROM reporting.stock_movements m
          CROSS JOIN LATERAL (VALUES (m.to_location_id, 1), (m.from_location_id, -1)) AS x(location_id, sg)
          LEFT JOIN reporting.inventory_locations loc ON loc.id = x.location_id AND loc.organization_id = @org
          WHERE m.organization_id = @org AND m.business_date <= @asof AND x.location_id IS NOT NULL
        ), pool AS (
          SELECT metal_id, CASE WHEN sum(sg * fine_weight) > 0 THEN sum(sg * cost_value) / sum(sg * fine_weight) END AS rate
          FROM legs WHERE valuation_method = 'Average' AND NOT is_piece GROUP BY metal_id
        ), items AS (
          SELECT g.unit_id, g.location_id, g.category_id, g.purity_id, g.metal_id, g.is_piece, g.valuation_method, sum(g.sg * g.pieces) AS pieces,
                 sum(g.sg * g.gross_weight) AS gross, sum(g.sg * g.net_weight) AS net, sum(g.sg * g.fine_weight) AS fine, sum(g.sg * g.cost_value) AS cost
          FROM legs g GROUP BY g.item, g.unit_id, g.location_id, g.category_id, g.purity_id, g.metal_id, g.is_piece, g.valuation_method
        ), onhand AS (
          SELECT i.unit_id, i.location_id, i.category_id, i.purity_id, i.pieces, i.gross, CASE WHEN i.is_piece THEN i.net ELSE i.gross END AS net, i.fine,
                 CASE WHEN NOT i.is_piece AND i.valuation_method = 'Average' THEN COALESCE(round(p.rate * i.fine, 2), 0) ELSE i.cost END AS value
          FROM items i LEFT JOIN pool p ON p.metal_id = i.metal_id
          WHERE {filters}
        )
        """;

    /// <summary>The report filters of <see cref="OnHandCte"/>: locations, categories, purities (null = all) and the caller's branches.</summary>
    private const string Filters = """
        (@locs::uuid[] IS NULL OR i.location_id = ANY(@locs)) AND (@cats::uuid[] IS NULL OR i.category_id = ANY(@cats))
            AND (@purs::uuid[] IS NULL OR i.purity_id = ANY(@purs)) {scope:i}
        """;

    /// <summary>Reconciliation (company-wide, today's stock): key branch|location|category|purity, pieces, gross, net, fine, value; plus the movement count.</summary>
    /// <remarks>No filter and no branch scope: the reconciliation binds only <c>@org</c>.</remarks>
    public static readonly string Reconciliation = OnHandCte.Replace("@asof", "'infinity'::date", StringComparison.Ordinal)
        .Replace("{filters}", "TRUE", StringComparison.Ordinal) + """
        SELECT unit_id::text || '|' || location_id::text || '|' || category_id::text || '|' || purity_id::text, sum(pieces)::bigint, sum(gross), sum(net), sum(fine), sum(value)
        FROM onhand GROUP BY unit_id, location_id, category_id, purity_id
        UNION ALL
        SELECT 'movements', count(*), 0, 0, 0, 0 FROM reporting.stock_movements WHERE organization_id = @org
        """;

    public static readonly string Summary = OnHandCte.Replace("{filters}", Filters, StringComparison.Ordinal) + """
        , grouped AS (
          SELECT CASE WHEN @g_unit THEN unit_id END AS unit_id, CASE WHEN @g_loc THEN location_id END AS location_id,
                 CASE WHEN @g_cat THEN category_id END AS category_id, CASE WHEN @g_pur THEN purity_id END AS purity_id,
                 CASE WHEN @g_main THEN k.main_category_id END AS main_id, CASE WHEN @g_main OR @g_cat THEN max(k.main_category_code) END AS main_code,
                 CASE WHEN @g_main OR @g_cat THEN max(k.main_category_name) END AS main_name, CASE WHEN @g_main THEN max(k.main_category_sort_order) END AS main_sort,
                 sum(pieces)::bigint AS pieces, sum(gross) AS gross, sum(net) AS net, sum(fine) AS fine, sum(value) AS value
          FROM onhand LEFT JOIN reporting.inventory_categories k ON k.id = onhand.category_id AND k.organization_id = @org GROUP BY 1, 2, 3, 4, 5
          HAVING @zero OR sum(pieces) <> 0 OR sum(gross) <> 0 OR sum(net) <> 0 OR sum(fine) <> 0 OR sum(value) <> 0
        )
        SELECT s.unit_id, s.location_id, l.code, l.name, s.category_id, c.code, c.name, s.purity_id, p.code, s.pieces, s.gross, s.net, s.fine, s.value,
               s.main_id, s.main_code, s.main_name, s.main_sort
        FROM grouped s
        LEFT JOIN reporting.inventory_locations l ON l.id = s.location_id AND l.organization_id = @org
        LEFT JOIN reporting.inventory_categories c ON c.id = s.category_id AND c.organization_id = @org
        LEFT JOIN reporting.inventory_purities p ON p.id = s.purity_id AND p.organization_id = @org
        """;
}

/// <summary>C12b report SQL (stock summary, stock ledger, karigar entries, board rates, Inventory reference, sales per day).</summary>
public sealed partial class SqlOperationalReportReader
{
    // Legs of the selection: a leg's branch is its location's branch; the selection is the locations asked for, else the scope's branches.
    private const string LedgerCte = """
        WITH legs AS (
          SELECT m.movement_id, m.document_id, m.document_type, m.document_number, m.line_no, m.movement_type, m.business_date, m.occurred_at, m.tag_number,
                 m.lot_number, m.category_id, m.purity_id, m.from_location_id, m.to_location_id, x.location_id, x.sg, COALESCE(loc.unit_id, m.unit_id) AS unit_id,
                 m.pieces, m.gross_weight, m.net_weight, m.fine_weight, m.cost_value
          FROM reporting.stock_movements m
          CROSS JOIN LATERAL (VALUES (m.to_location_id, 1), (m.from_location_id, -1)) AS x(location_id, sg)
          LEFT JOIN reporting.inventory_locations loc ON loc.id = x.location_id AND loc.organization_id = @org
          WHERE m.organization_id = @org AND m.business_date <= @to AND x.location_id IS NOT NULL
            AND (@cats::uuid[] IS NULL OR m.category_id = ANY(@cats)) AND (@purs::uuid[] IS NULL OR m.purity_id = ANY(@purs))
            AND (@tag::text IS NULL OR m.tag_number = @tag) AND (@lot::text IS NULL OR m.lot_number = @lot)
            AND (@types::text[] IS NULL OR m.movement_type = ANY(@types))
        ), sel AS (
          SELECT * FROM legs l WHERE (@locs::uuid[] IS NULL OR l.location_id = ANY(@locs)) {scope:l}
        )
        """;

    private const string LedgerOrder = "business_date, occurred_at, document_number, line_no, sg, movement_id";

    public async Task<IReadOnlyList<StockSummaryRowDto>> StockSummaryAsync(Guid companyId, ReportScope scope, StockSummaryFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var command = OperationalCommand.Create(context, scope, StockOnHandSql.Summary);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "asof", NpgsqlDbType.Date, filter.AsOf);
        StockFilters(command, filter.LocationIds, filter.CategoryIds, filter.PurityIds);
        LedgerSql.Add(command, "g_unit", NpgsqlDbType.Boolean, filter.GroupBy.Contains(StockSummaryGroups.Branch));
        LedgerSql.Add(command, "g_loc", NpgsqlDbType.Boolean, filter.GroupBy.Contains(StockSummaryGroups.Location));
        LedgerSql.Add(command, "g_cat", NpgsqlDbType.Boolean, filter.GroupBy.Contains(StockSummaryGroups.Category));
        LedgerSql.Add(command, "g_main", NpgsqlDbType.Boolean, filter.GroupBy.Contains(StockSummaryGroups.MainCategory));
        LedgerSql.Add(command, "g_pur", NpgsqlDbType.Boolean, filter.GroupBy.Contains(StockSummaryGroups.Purity));
        LedgerSql.Add(command, "zero", NpgsqlDbType.Boolean, filter.IncludeZero);
        return await ListAsync(command, r => new StockSummaryRowDto(Id(r, 0), null, Id(r, 1), Text(r, 2), Text(r, 3), Id(r, 4), Text(r, 5), Text(r, 6), Id(r, 7), Text(r, 8),
            r.GetInt64(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), Id(r, 14), Text(r, 15), Text(r, 16), r.IsDBNull(17) ? null : r.GetInt32(17)),
            cancellationToken);
    }

    public async Task<StockLedgerSlice> StockLedgerAsync(Guid companyId, ReportScope scope, StockLedgerFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var (opening, count, movement) = await SingleAsync(LedgerCommand(companyId, scope, filter, $"""
            {LedgerCte}
            SELECT {LedgerSums("business_date < @from")}, count(*) FILTER (WHERE business_date >= @from), {LedgerSums("business_date >= @from")} FROM sel
            """), r => (Balance(r, 0), r.GetInt64(5), Balance(r, 6)), cancellationToken);
        var page = await ListAsync(LedgerCommand(companyId, scope, filter, $"""
            {LedgerCte}
            SELECT z.movement_id, z.business_date, z.occurred_at, z.document_id, z.document_type, z.document_number, z.line_no, z.movement_type, z.unit_id, z.tag_number,
                   z.lot_number, z.category_id, c.code, z.purity_id, p.code, z.from_location_id, lf.code, z.to_location_id, lt.code, z.sg,
                   z.sg * z.pieces, z.sg * z.gross_weight, z.sg * z.net_weight, z.sg * z.fine_weight, z.sg * z.cost_value, z.rp, z.rg, z.rn, z.rf, z.rv, c.main_category_name
            FROM (
              SELECT s.*, sum(s.sg * s.pieces) OVER w AS rp, sum(s.sg * s.gross_weight) OVER w AS rg, sum(s.sg * s.net_weight) OVER w AS rn,
                     sum(s.sg * s.fine_weight) OVER w AS rf, sum(s.sg * s.cost_value) OVER w AS rv
              FROM sel s WHERE s.business_date >= @from
              WINDOW w AS (ORDER BY {LedgerOrder} ROWS UNBOUNDED PRECEDING)
            ) z
            LEFT JOIN reporting.inventory_categories c ON c.id = z.category_id AND c.organization_id = @org
            LEFT JOIN reporting.inventory_purities p ON p.id = z.purity_id AND p.organization_id = @org
            LEFT JOIN reporting.inventory_locations lf ON lf.id = z.from_location_id AND lf.organization_id = @org
            LEFT JOIN reporting.inventory_locations lt ON lt.id = z.to_location_id AND lt.organization_id = @org
            ORDER BY {LedgerOrder.Replace("business_date", "z.business_date", StringComparison.Ordinal)} OFFSET @offset LIMIT @limit
            """, offset, limit), r => LedgerRow(r, opening), cancellationToken);
        return new StockLedgerSlice(opening, count, movement, page);
    }

    public async Task<IReadOnlyList<KarigarEntryRow>> KarigarEntriesAsync(
        Guid companyId, ReportScope scope, DateOnly? from, DateOnly to, Guid? partyId, IReadOnlyCollection<Guid>? metalIds, CancellationToken cancellationToken)
    {
        var command = OperationalCommand.Create(context, scope, """
            SELECT e.entry_id, e.unit_id, e.party_id, e.metal_id, e.entry_date, e.document_type, e.document_id, e.document_number, e.debit_weight, e.credit_weight,
                   e.owed_value_change, e.created_at
            FROM reporting.karigar_metal_entries e
            WHERE e.organization_id = @org AND e.entry_date <= @to AND (@from::date IS NULL OR e.entry_date >= @from)
              AND (@party::uuid IS NULL OR e.party_id = @party) AND (@metals::uuid[] IS NULL OR e.metal_id = ANY(@metals)) {scope:e}
            ORDER BY e.entry_date, e.created_at, e.entry_id
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, partyId);
        LedgerSql.Add(command, "metals", NpgsqlDbType.Array | NpgsqlDbType.Uuid, metalIds?.ToArray());
        return await ListAsync(command, r => new KarigarEntryRow(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetGuid(3), r.GetFieldValue<DateOnly>(4), r.GetString(5),
            r.GetGuid(6), r.GetString(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10), r.GetFieldValue<DateTimeOffset>(11)), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> PartiesAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(partyIds);
        if (partyIds.Count == 0)
        {
            return new Dictionary<Guid, (string, string)>();
        }

        var command = LedgerSql.Command(context, "SELECT id, code, name FROM reporting.parties WHERE organization_id = @org AND id = ANY(@ids)");
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid, partyIds.ToArray());
        var rows = await ListAsync(command, r => (Id: r.GetGuid(0), Code: r.GetString(1), Name: r.GetString(2)), cancellationToken);
        return rows.ToDictionary(r => r.Id, r => (r.Code, r.Name));
    }

    public async Task<IReadOnlyList<BoardRateRow>> BoardRatesAsync(Guid companyId, Guid metalId, DateOnly to, CancellationToken cancellationToken)
    {
        var command = LedgerSql.Command(context, """
            SELECT rate_id, purity_id, purity_code, rate_date, effective_at, rate_per_gram, source, approved_by
            FROM reporting.board_rates WHERE organization_id = @org AND metal_id = @metal AND rate_date <= @to
            ORDER BY rate_date, effective_at, rate_id
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "metal", NpgsqlDbType.Uuid, metalId);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        return await ListAsync(command, r => new BoardRateRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetFieldValue<DateTimeOffset>(4),
            r.GetDecimal(5), r.GetString(6), Text(r, 7)), cancellationToken);
    }

    public async Task<InventoryReferenceSet> InventoryReferenceAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var metals = await ListAsync(OrgCommand(companyId, "SELECT id, code, name, active FROM reporting.inventory_metals WHERE organization_id = @org ORDER BY code, id"),
            r => new InventoryMetalDto(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)), cancellationToken);
        var purities = await ListAsync(OrgCommand(companyId, """
            SELECT id, metal_id, code, name, purity_percent, is_basis, sort_order, active FROM reporting.inventory_purities WHERE organization_id = @org ORDER BY sort_order, code, id
            """), r => new InventoryPurityDto(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetBoolean(5), r.GetInt32(6), r.GetBoolean(7)),
            cancellationToken);
        var categories = await ListAsync(OrgCommand(companyId, """
            SELECT id, code, name, kind, active, main_category_id, main_category_code, main_category_name FROM reporting.inventory_categories WHERE organization_id = @org
            ORDER BY main_category_id IS NULL, main_category_sort_order, main_category_code, code, id
            """),
            r => new InventoryCategoryDto(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), Id(r, 5), Text(r, 6), Text(r, 7)), cancellationToken);
        var locations = await ListAsync(OrgCommand(companyId, """
            SELECT id, unit_id, code, name, location_type, party_id, active FROM reporting.inventory_locations WHERE organization_id = @org ORDER BY code, id
            """), r => new InventoryLocationDto(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), Id(r, 5), r.GetBoolean(6)), cancellationToken);
        return new InventoryReferenceSet(metals, purities, categories, locations);
    }

    public async Task<IReadOnlyList<SalesDayRow>> SalesByDayAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var command = OperationalCommand.Create(context, scope, """
            SELECT d.document_date, count(*) FILTER (WHERE d.document_type = 'Invoice'), count(*) FILTER (WHERE d.document_type = 'Return'),
                   sum(CASE WHEN d.document_type = 'Return' THEN -d.total ELSE d.total END), sum(CASE WHEN d.document_type = 'Return' THEN -d.taxable ELSE d.taxable END),
                   sum(CASE WHEN d.document_type = 'Return' THEN -d.net_weight ELSE d.net_weight END),
                   sum(CASE WHEN d.document_type = 'Return' THEN -d.fine_weight ELSE d.fine_weight END)
            FROM reporting.sales_documents d
            WHERE d.organization_id = @org AND d.document_date BETWEEN @from AND @to {scope:d}
            GROUP BY d.document_date ORDER BY d.document_date
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        return await ListAsync(command, r => new SalesDayRow(r.GetFieldValue<DateOnly>(0), r.GetInt64(1), r.GetInt64(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5),
            r.GetDecimal(6)), cancellationToken);
    }

    public async Task<IReadOnlyList<ReportFormPartyDto>> KarigarPartiesAsync(Guid companyId, CancellationToken cancellationToken) =>
        await ListAsync(OrgCommand(companyId, """
            SELECT k.party_id, COALESCE(p.party_type, ''), COALESCE(p.code, ''), COALESCE(p.name, k.party_id::text), COALESCE(p.active, true)
            FROM (SELECT DISTINCT party_id FROM reporting.karigar_metal_entries WHERE organization_id = @org) k
            LEFT JOIN reporting.parties p ON p.id = k.party_id AND p.organization_id = @org
            ORDER BY 4, 1
            """), r => new ReportFormPartyDto(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4)), cancellationToken);

    private DbCommand OrgCommand(Guid companyId, string sql)
    {
        var command = LedgerSql.Command(context, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        return command;
    }

    private DbCommand LedgerCommand(Guid companyId, ReportScope scope, StockLedgerFilter filter, string sql, int? offset = null, int? limit = null)
    {
        var command = OperationalCommand.Create(context, scope, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, filter.From);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, filter.To);
        StockFilters(command, filter.LocationIds, filter.CategoryIds, filter.PurityIds);
        LedgerSql.Add(command, "tag", NpgsqlDbType.Text, filter.Tag);
        LedgerSql.Add(command, "lot", NpgsqlDbType.Text, filter.Lot);
        LedgerSql.Add(command, "types", NpgsqlDbType.Array | NpgsqlDbType.Text, filter.MovementTypes?.ToArray());
        Page(command, offset, limit);
        return command;
    }

    private static void StockFilters(DbCommand command, IReadOnlyCollection<Guid>? locations, IReadOnlyCollection<Guid>? categories, IReadOnlyCollection<Guid>? purities)
    {
        LedgerSql.Add(command, "locs", NpgsqlDbType.Array | NpgsqlDbType.Uuid, locations?.ToArray());
        LedgerSql.Add(command, "cats", NpgsqlDbType.Array | NpgsqlDbType.Uuid, categories?.ToArray());
        LedgerSql.Add(command, "purs", NpgsqlDbType.Array | NpgsqlDbType.Uuid, purities?.ToArray());
    }

    private static string LedgerSums(string condition) =>
        string.Join(", ", new[] { "pieces", "gross_weight", "net_weight", "fine_weight", "cost_value" }
            .Select(c => $"COALESCE(sum(sg * {c}) FILTER (WHERE {condition}), 0)"));

    private static StockLedgerBalanceDto Balance(DbDataReader r, int i) =>
        new(Convert.ToInt64(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture), r.GetDecimal(i + 1), r.GetDecimal(i + 2), r.GetDecimal(i + 3), r.GetDecimal(i + 4));

    private static StockLedgerRowDto LedgerRow(DbDataReader r, StockLedgerBalanceDto opening) => new(
        r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetFieldValue<DateTimeOffset>(2), r.GetGuid(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetString(7),
        r.GetGuid(8), null, Text(r, 9), Text(r, 10), r.GetGuid(11), Text(r, 12), r.GetGuid(13), Text(r, 14), Id(r, 15), Text(r, 16), Id(r, 17), Text(r, 18), r.GetInt32(19),
        Convert.ToInt64(r.GetValue(20), System.Globalization.CultureInfo.InvariantCulture), r.GetDecimal(21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(24),
        opening.Pieces + Convert.ToInt64(r.GetValue(25), System.Globalization.CultureInfo.InvariantCulture), opening.GrossWeight + r.GetDecimal(26),
        opening.NetWeight + r.GetDecimal(27), opening.FineWeight + r.GetDecimal(28), opening.Value + r.GetDecimal(29), Text(r, 30));
}
