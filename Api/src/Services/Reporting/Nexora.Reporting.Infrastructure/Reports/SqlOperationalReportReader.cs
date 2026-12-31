using System.Data.Common;
using System.Text.RegularExpressions;
using NpgsqlTypes;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// SQL of the C12a operational reports (OperationalReports.md §2.1–§2.4, task plan §2.3) over the operational projections. Every statement
/// on a branch-scoped table is built through <see cref="OperationalCommand"/> (scope placeholder, fail closed); returns are signed
/// negative here; totals are taken over the whole filtered set before paging; the order is fixed.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class SqlOperationalReportReader(ReportingDbContext context) : IOperationalReportReader
{
    private const string SalesFilter = """
        d.organization_id = @org AND d.document_date BETWEEN @from AND @to AND d.document_type = ANY(@types)
          AND (@party::uuid IS NULL OR d.party_id = @party)
        """;

    private const string SalesDocumentsCte = $"""
        WITH f AS (
          SELECT d.*, CASE WHEN d.document_type = 'Return' THEN -1 ELSE 1 END AS sg
          FROM reporting.sales_documents d
          WHERE {SalesFilter}
            AND (@cats::uuid[] IS NULL OR EXISTS (SELECT 1 FROM reporting.sales_document_lines x WHERE x.document_id = d.document_id AND x.category_id = ANY(@cats)))
            {"{scope:d}"}
        )
        """;

    private const string SalesLinesCte = $"""
        WITH f AS (
          SELECT l.*, d.document_date, d.document_number, d.document_type, d.unit_id, d.party_name, CASE WHEN d.document_type = 'Return' THEN -1 ELSE 1 END AS sg
          FROM reporting.sales_document_lines l JOIN reporting.sales_documents d ON d.document_id = l.document_id
          WHERE {SalesFilter} AND (@cats::uuid[] IS NULL OR l.category_id = ANY(@cats))
            {"{scope:d}"}
        )
        """;

    private const string PurchaseFilter = """
        d.organization_id = @org AND d.document_date BETWEEN @from AND @to AND d.document_type = ANY(@types)
          AND (@party::uuid IS NULL OR d.party_id = @party)
        """;

    private const string PurchaseDocumentsCte = $"""
        WITH f AS (
          SELECT d.*, CASE WHEN d.document_type = 'Return' THEN -1 ELSE 1 END AS sg
          FROM reporting.purchase_documents d
          WHERE {PurchaseFilter}
            AND ((@kinds::text[] IS NULL AND @cats::uuid[] IS NULL) OR EXISTS (
                  SELECT 1 FROM reporting.purchase_document_lines x WHERE x.document_id = d.document_id
                    AND (@kinds::text[] IS NULL OR x.line_kind = ANY(@kinds)) AND (@cats::uuid[] IS NULL OR x.category_id = ANY(@cats))))
            {"{scope:d}"}
        )
        """;

    private const string PurchaseLinesCte = $"""
        WITH f AS (
          SELECT l.*, d.document_date, d.document_number, d.document_type, d.unit_id, d.party_name, d.supplier_bill_no,
                 CASE WHEN d.document_type = 'Return' THEN -1 ELSE 1 END AS sg
          FROM reporting.purchase_document_lines l JOIN reporting.purchase_documents d ON d.document_id = l.document_id
          WHERE {PurchaseFilter} AND (@kinds::text[] IS NULL OR l.line_kind = ANY(@kinds)) AND (@cats::uuid[] IS NULL OR l.category_id = ANY(@cats))
            {"{scope:d}"}
        )
        """;

    // Output (sales) and input (purchases) per group key with the B2B / inter-state split; returns netted negative, and listed again as
    // notes (positive). The group parts not chosen are NULL.
    private const string GstSql = $"""
        WITH s AS (
          SELECT d.document_type = 'Return' AS ret, d.document_id, d.b2b, d.inter_state, l.tax_rate_percent AS rate,
                 CASE WHEN @g = 'hsn' THEN COALESCE(l.hsn_code, '') END AS hsn, CASE WHEN @g = 'state' THEN COALESCE(d.state_code, '') END AS st,
                 l.taxable AS amount, l.cgst, l.sgst, l.utgst, l.igst, l.cess
          FROM reporting.sales_documents d JOIN reporting.sales_document_lines l ON l.document_id = d.document_id
          WHERE d.organization_id = @org AND d.document_date BETWEEN @from AND @to {"{scope:d}"}
        ), p AS (
          SELECT d.document_type = 'Return' AS ret, d.document_id, d.b2b, d.inter_state, COALESCE(l.tax_rate_percent, 0) AS rate,
                 CASE WHEN @g = 'hsn' THEN COALESCE(l.hsn_code, '') END AS hsn, CASE WHEN @g = 'state' THEN COALESCE(d.state_code, '') END AS st,
                 l.amount, l.cgst, l.sgst, l.utgst, l.igst, l.cess
          FROM reporting.purchase_documents d JOIN reporting.purchase_document_lines l ON l.document_id = d.document_id
          WHERE d.organization_id = @org AND d.document_date BETWEEN @from AND @to {"{scope:d}"}
        )
        SELECT 'Output', rate, hsn, st, b2b, inter_state, count(DISTINCT document_id), {Signed}
        FROM s GROUP BY rate, hsn, st, b2b, inter_state
        UNION ALL
        SELECT 'CreditNotes', rate, hsn, st, b2b, inter_state, count(DISTINCT document_id), {Plain}
        FROM s WHERE ret GROUP BY rate, hsn, st, b2b, inter_state
        UNION ALL
        SELECT 'Input', rate, hsn, st, b2b, inter_state, count(DISTINCT document_id), {Signed}
        FROM p GROUP BY rate, hsn, st, b2b, inter_state
        UNION ALL
        SELECT 'DebitNotes', rate, hsn, st, b2b, inter_state, count(DISTINCT document_id), {Plain}
        FROM p WHERE ret GROUP BY rate, hsn, st, b2b, inter_state
        ORDER BY 1, 2, 3, 4, 5, 6
        """;

    private const string Signed = """
        sum(CASE WHEN ret THEN -amount ELSE amount END), sum(CASE WHEN ret THEN -cgst ELSE cgst END), sum(CASE WHEN ret THEN -sgst ELSE sgst END),
        sum(CASE WHEN ret THEN -utgst ELSE utgst END), sum(CASE WHEN ret THEN -igst ELSE igst END), sum(CASE WHEN ret THEN -cess ELSE cess END)
        """;

    private const string Plain = "sum(amount), sum(cgst), sum(sgst), sum(utgst), sum(igst), sum(cess)";

    private const string OrdersCte = """
        WITH f AS (
          SELECT o.*, (o.promised_date - @asof) AS days, (o.status = ANY(@open) AND o.promised_date < @asof) AS overdue
          FROM reporting.sales_orders o
          WHERE o.organization_id = @org AND o.status = ANY(@statuses)
            AND (@karigar::uuid IS NULL OR o.karigar_id = @karigar) AND (@party::uuid IS NULL OR o.party_id = @party)
            AND (@cats::uuid[] IS NULL OR EXISTS (SELECT 1 FROM reporting.sales_order_lines x WHERE x.order_id = o.order_id AND x.category_id = ANY(@cats)))
            {scope:o}
        ), g AS (SELECT * FROM f WHERE NOT @overdue_only OR overdue)
        """;

    // The current main category of a line's item category (f = the lines).
    private const string MainCategoryName =
        "(SELECT k.main_category_name FROM reporting.inventory_categories k WHERE k.id = f.category_id AND k.organization_id = @org)";

    // Category totals: the key columns read by CategoryRow, and the join and grouping over the lines f.
    private const string CategoryKeys = """
        c.main_category_id, c.main_category_code, c.main_category_name, COALESCE(c.main_category_sort_order, 0), f.category_id, COALESCE(c.code, max(f.category_code)), c.name,
               count(*)
        """;

    private const string CategoryGrouping = """
        LEFT JOIN reporting.inventory_categories c ON c.id = f.category_id AND c.organization_id = @org
        GROUP BY f.category_id, c.id, CASE WHEN f.category_id IS NULL THEN f.category_code END
        """;

    public async Task<OperationalCompanyState> CompanyStateAsync(Guid companyId, CancellationToken cancellationToken)
    {
        await using var command = LedgerSql.Command(context, """
            SELECT operational_status, operational_last_event_at, reconciliation_status, last_reconciled_at FROM reporting.reporting_companies WHERE organization_id = @org
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new OperationalCompanyState(reader.GetString(0), Time(reader, 1), reader.GetString(2), Time(reader, 3))
            : new OperationalCompanyState("NotLoaded", null, "NotRun", null);
    }

    public async Task<(SalesRegisterTotalsDto Totals, IReadOnlyList<SalesRegisterDocumentDto> Rows)> SalesDocumentsAsync(
        Guid companyId, ReportScope scope, SalesRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        var totals = await SingleAsync(SalesCommand(companyId, scope, filter, $"""
            {SalesDocumentsCte}
            SELECT count(*), (SELECT count(*) FROM reporting.sales_document_lines x JOIN f ON f.document_id = x.document_id), COALESCE(sum(sg * pieces), 0),
                   {SumOf("gross_weight", "net_weight", "fine_weight", "metal_value", "value_addition", "making", "stones", "hallmarking", "discount", "service_charges",
                          "taxable", "cgst", "sgst", "utgst", "igst", "cess", "round_off", "total")}
            FROM f
            """), SalesTotals, cancellationToken);
        var rows = await ListAsync(SalesCommand(companyId, scope, filter, $"""
            {SalesDocumentsCte}
            SELECT document_id, document_date, document_number, document_type, unit_id, party_id, party_name, is_walk_in, b2b, inter_state, state_code, order_number,
                   original_document_number, sg * pieces, sg * gross_weight, sg * net_weight, sg * fine_weight, sg * metal_value, sg * value_addition, sg * making,
                   sg * stones, sg * hallmarking, sg * discount, sg * service_charges, sg * taxable, sg * cgst, sg * sgst, sg * utgst, sg * igst, sg * cess,
                   sg * round_off, sg * total, tender_summary
            FROM f ORDER BY document_date, document_number, document_id OFFSET @offset LIMIT @limit
            """, offset, limit), r => new SalesRegisterDocumentDto(
            r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetString(3), r.GetGuid(4), null, Id(r, 5), r.GetString(6), r.GetBoolean(7), r.GetBoolean(8),
            r.GetBoolean(9), Text(r, 10), Text(r, 11), Text(r, 12), r.GetInt32(13), r.GetDecimal(14), r.GetDecimal(15), r.GetDecimal(16), r.GetDecimal(17), r.GetDecimal(18),
            r.GetDecimal(19), r.GetDecimal(20), r.GetDecimal(21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(24), r.GetDecimal(25), r.GetDecimal(26), r.GetDecimal(27),
            r.GetDecimal(28), r.GetDecimal(29), r.GetDecimal(30), r.GetDecimal(31), Text(r, 32)), cancellationToken);
        return (totals, rows);
    }

    public async Task<(SalesRegisterTotalsDto Totals, IReadOnlyList<SalesRegisterLineDto> Rows)> SalesLinesAsync(
        Guid companyId, ReportScope scope, SalesRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        var totals = await SingleAsync(SalesCommand(companyId, scope, filter, $"""
            {SalesLinesCte}
            SELECT count(DISTINCT document_id), count(*), COALESCE(sum(sg * pieces), 0),
                   {SumOf("gross_weight", "net_weight", "fine_weight", "metal_value", "value_addition", "making", "stones", "hallmarking", "discount", "service_charge",
                          "taxable", "cgst", "sgst", "utgst", "igst", "cess")}, 0::numeric, COALESCE(sum(sg * line_value), 0)
            FROM f
            """), SalesTotals, cancellationToken);
        var rows = await ListAsync(SalesCommand(companyId, scope, filter, $"""
            {SalesLinesCte}
            SELECT document_id, document_date, document_number, document_type, unit_id, party_name, line_no, line_kind, tag_number, description, category_id,
                   category_code, purity_code, hsn_code, tax_code, tax_rate_percent, sg * pieces, sg * gross_weight, sg * stone_weight, sg * net_weight,
                   sg * fine_weight, rate_per_gram, sg * metal_value, sg * value_addition, sg * making, sg * stones, sg * hallmarking, sg * service_charge,
                   sg * discount, sg * taxable, sg * cgst, sg * sgst, sg * utgst, sg * igst, sg * cess, sg * line_value, {MainCategoryName}
            FROM f ORDER BY document_date, document_number, document_id, line_no OFFSET @offset LIMIT @limit
            """, offset, limit), r => new SalesRegisterLineDto(
            r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetString(3), r.GetGuid(4), null, r.GetString(5), r.GetInt32(6), r.GetString(7), Text(r, 8),
            r.GetString(9), r.GetGuid(10), r.GetString(11), Text(r, 12), Text(r, 13), Text(r, 14), r.GetDecimal(15), r.GetInt32(16), r.GetDecimal(17), r.GetDecimal(18),
            r.GetDecimal(19), r.GetDecimal(20), Dec(r, 21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(24), r.GetDecimal(25), r.GetDecimal(26), r.GetDecimal(27),
            r.GetDecimal(28), r.GetDecimal(29), r.GetDecimal(30), r.GetDecimal(31), r.GetDecimal(32), r.GetDecimal(33), r.GetDecimal(34), r.GetDecimal(35), Text(r, 36)),
            cancellationToken);
        return (totals, rows);
    }

    public async Task<(PurchaseRegisterTotalsDto Totals, IReadOnlyList<PurchaseRegisterDocumentDto> Rows)> PurchaseDocumentsAsync(
        Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        var totals = await SingleAsync(PurchaseCommand(companyId, scope, filter, $"""
            {PurchaseDocumentsCte}
            SELECT count(*), (SELECT count(*) FROM reporting.purchase_document_lines x JOIN f ON f.document_id = x.document_id),
                   {SumOf("gross_weight", "net_weight", "fine_weight", "taxable", "cgst", "sgst", "utgst", "igst", "cess", "tax", "round_off", "total")}
            FROM f
            """), PurchaseTotals, cancellationToken);
        var rows = await ListAsync(PurchaseCommand(companyId, scope, filter, $"""
            {PurchaseDocumentsCte}
            SELECT document_id, document_date, document_number, document_type, unit_id, party_id, party_name, supplier_bill_no, due_date, b2b, inter_state, state_code,
                   tax_treatment, original_document_number, sg * gross_weight, sg * net_weight, sg * fine_weight, sg * taxable, sg * cgst, sg * sgst, sg * utgst,
                   sg * igst, sg * cess, sg * tax, sg * round_off, sg * total
            FROM f ORDER BY document_date, document_number, document_id OFFSET @offset LIMIT @limit
            """, offset, limit), r => new PurchaseRegisterDocumentDto(
            r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetString(3), r.GetGuid(4), null, r.GetGuid(5), r.GetString(6), Text(r, 7), Date(r, 8),
            r.GetBoolean(9), r.GetBoolean(10), Text(r, 11), r.GetString(12), Text(r, 13), r.GetDecimal(14), r.GetDecimal(15), r.GetDecimal(16), r.GetDecimal(17),
            r.GetDecimal(18), r.GetDecimal(19), r.GetDecimal(20), r.GetDecimal(21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(24), r.GetDecimal(25)), cancellationToken);
        return (totals, rows);
    }

    public async Task<(PurchaseRegisterTotalsDto Totals, IReadOnlyList<PurchaseRegisterLineDto> Rows)> PurchaseLinesAsync(
        Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        var totals = await SingleAsync(PurchaseCommand(companyId, scope, filter, $"""
            {PurchaseLinesCte}
            SELECT count(DISTINCT document_id), count(*),
                   {SumOf("COALESCE(gross_weight, 0)", "COALESCE(net_weight, 0)", "COALESCE(fine_weight, 0)", "amount", "cgst", "sgst", "utgst", "igst", "cess",
                          "(cgst + sgst + utgst + igst + cess)")}, 0::numeric, COALESCE(sum(sg * (amount + cgst + sgst + utgst + igst + cess)), 0)
            FROM f
            """), PurchaseTotals, cancellationToken);
        var rows = await ListAsync(PurchaseCommand(companyId, scope, filter, $"""
            {PurchaseLinesCte}
            SELECT document_id, document_date, document_number, document_type, unit_id, party_name, supplier_bill_no, line_no, line_kind, description, category_id,
                   category_code, purity_percent, hsn_code, tax_code, tax_rate_percent, sg * gross_weight, sg * stone_weight, sg * net_weight, sg * fine_weight,
                   sg * amount, sg * cgst, sg * sgst, sg * utgst, sg * igst, sg * cess, sg * (cgst + sgst + utgst + igst + cess),
                   {MainCategoryName}
            FROM f ORDER BY document_date, document_number, document_id, line_no OFFSET @offset LIMIT @limit
            """, offset, limit), r => new PurchaseRegisterLineDto(
            r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetString(3), r.GetGuid(4), null, r.GetString(5), Text(r, 6), r.GetInt32(7), r.GetString(8),
            r.GetString(9), r.GetGuid(10), r.GetString(11), Dec(r, 12), Text(r, 13), Text(r, 14), Dec(r, 15), Dec(r, 16), Dec(r, 17), Dec(r, 18), Dec(r, 19), r.GetDecimal(20),
            r.GetDecimal(21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(24), r.GetDecimal(25), r.GetDecimal(26), Text(r, 27)), cancellationToken);
        return (totals, rows);
    }

    public async Task<IReadOnlyList<Guid>> CategoriesOfMainAsync(Guid companyId, IReadOnlyCollection<Guid> mainCategoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mainCategoryIds);
        var command = LedgerSql.Command(context, "SELECT id FROM reporting.inventory_categories WHERE organization_id = @org AND main_category_id = ANY(@mains)");
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "mains", NpgsqlDbType.Array | NpgsqlDbType.Uuid, mainCategoryIds.ToArray());
        return await ListAsync(command, r => r.GetGuid(0), cancellationToken);
    }

    public async Task<IReadOnlyList<CategoryTotalRow>> SalesCategoryTotalsAsync(Guid companyId, ReportScope scope, SalesRegisterFilter filter, CancellationToken cancellationToken) =>
        await ListAsync(SalesCommand(companyId, scope, filter, $"""
            {SalesLinesCte}
            SELECT {CategoryKeys}, COALESCE(sum(sg * pieces), 0), {SumOf("gross_weight", "net_weight", "fine_weight", "taxable", "(cgst + sgst + utgst + igst + cess)", "line_value")}
            FROM f {CategoryGrouping}
            """), r => CategoryRow(r, new CategoryFiguresDto(r.GetInt64(7), r.GetInt64(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13),
            r.GetDecimal(14))), cancellationToken);

    public async Task<IReadOnlyList<CategoryTotalRow>> PurchaseCategoryTotalsAsync(
        Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, CancellationToken cancellationToken) =>
        await ListAsync(PurchaseCommand(companyId, scope, filter, $"""
            {PurchaseLinesCte}
            SELECT {CategoryKeys}, {SumOf("COALESCE(gross_weight, 0)", "COALESCE(net_weight, 0)", "COALESCE(fine_weight, 0)", "amount",
                "(cgst + sgst + utgst + igst + cess)", "(amount + cgst + sgst + utgst + igst + cess)")}
            FROM f {CategoryGrouping}
            """), r => CategoryRow(r, new CategoryFiguresDto(r.GetInt64(7), null, r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12),
            r.GetDecimal(13))), cancellationToken);

    public async Task<IReadOnlyList<CategoryTotalRow>> OrderCategoryTotalsAsync(Guid companyId, ReportScope scope, OrderBookFilter filter, CancellationToken cancellationToken) =>
        await ListAsync(OrderCommand(companyId, scope, filter, $"""
            {OrdersCte}, l AS (
              SELECT x.category_id, x.category_code, x.est_net_weight FROM reporting.sales_order_lines x JOIN g ON g.order_id = x.order_id
              WHERE @cats::uuid[] IS NULL OR x.category_id = ANY(@cats)
            )
            SELECT {CategoryKeys}, COALESCE(sum(f.est_net_weight), 0) FROM l AS f {CategoryGrouping}
            """), r => CategoryRow(r, new CategoryFiguresDto(r.GetInt64(7), null, null, r.GetDecimal(8), null, null, null, null)), cancellationToken);

    private static CategoryTotalRow CategoryRow(DbDataReader r, CategoryFiguresDto figures) =>
        new(Id(r, 0), Text(r, 1), Text(r, 2), r.GetInt32(3), new CategoryTotalDto(Id(r, 4), r.GetString(5), Text(r, 6), figures));

    public async Task<IReadOnlyList<GstSummaryRowDto>> GstAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, string groupBy, CancellationToken cancellationToken)
    {
        var command = OperationalCommand.Create(context, scope, GstSql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        LedgerSql.Add(command, "g", NpgsqlDbType.Text, groupBy);
        return await ListAsync(command, r =>
        {
            decimal Amount(int i) => r.IsDBNull(i) ? 0m : r.GetDecimal(i);
            var (cgst, sgst, utgst, igst, cess) = (Amount(8), Amount(9), Amount(10), Amount(11), Amount(12));
            return new GstSummaryRowDto(r.GetString(0), r.GetDecimal(1), Text(r, 2), Text(r, 3), null, r.GetBoolean(4), r.GetBoolean(5), r.GetInt64(6), Amount(7), cgst, sgst,
                utgst, igst, cess, cgst + sgst + utgst + igst + cess);
        }, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> TaxRegionNamesAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var command = LedgerSql.Command(context, "SELECT state_code, name FROM reporting.tax_regions WHERE organization_id = @org");
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        var rows = await ListAsync(command, r => (Code: r.GetString(0), Name: r.GetString(1)), cancellationToken);
        return rows.ToDictionary(r => r.Code, r => r.Name, StringComparer.Ordinal);
    }

    public async Task<(OrderBookTotalsDto Totals, IReadOnlyList<OrderBookRowDto> Rows)> OrdersAsync(
        Guid companyId, ReportScope scope, OrderBookFilter filter, int offset, int limit, CancellationToken cancellationToken)
    {
        var totals = await SingleAsync(OrderCommand(companyId, scope, filter, $"""
            {OrdersCte}
            SELECT count(*), count(*) FILTER (WHERE overdue), COALESCE(sum(advance_held), 0), COALESCE(sum(est_total), 0) FROM g
            """), r => new OrderBookTotalsDto(r.GetInt64(0), r.GetInt64(1), r.GetDecimal(2), r.GetDecimal(3)), cancellationToken);
        var rows = await ListAsync(OrderCommand(companyId, scope, filter, $"""
            {OrdersCte}
            SELECT order_id, order_number, order_type, status, unit_id, party_id, party_name, karigar_id, karigar_name, job_order_number, job_order_status,
                   booking_date, promised_date, ready_at, days, overdue, rate_option, locked_net_weight, invoiced_weight, est_net_weight, est_total, advance_held,
                   snapshot_version
            FROM g ORDER BY promised_date, order_number, order_id OFFSET @offset LIMIT @limit
            """, offset, limit), r => new OrderBookRowDto(
            r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetGuid(4), null, r.GetGuid(5), r.GetString(6), Id(r, 7), Text(r, 8), Text(r, 9), Text(r, 10),
            r.GetFieldValue<DateOnly>(11), r.GetFieldValue<DateOnly>(12), Time(r, 13), r.GetInt32(14), r.GetBoolean(15), r.GetBoolean(15) ? -r.GetInt32(14) : 0,
            r.GetString(16), [], Dec(r, 17), Dec(r, 18), r.GetDecimal(19), r.GetDecimal(20), r.GetDecimal(21), r.GetInt64(22)), cancellationToken);
        if (rows.Count == 0)
        {
            return (totals, rows);
        }

        // Rate locks of the page's orders (the ids are already within the scope).
        var command = LedgerSql.Command(context, """
            SELECT order_id, purity_code, rate_per_gram, locked_net_weight, invoiced_weight, tolerance_percent
            FROM reporting.sales_order_rate_locks WHERE order_id = ANY(@ids) ORDER BY order_id, purity_code
            """);
        LedgerSql.Add(command, "ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid, rows.Select(o => o.OrderId).ToArray());
        var locks = (await ListAsync(command, r => (Order: r.GetGuid(0), Lock: new OrderRateLockDto(r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5))),
            cancellationToken)).ToLookup(l => l.Order, l => l.Lock);
        return (totals, [.. rows.Select(o => o with { RateLocks = [.. locks[o.OrderId]] })]);
    }

    public async Task<IReadOnlyList<ReportFormCategoryDto>> CategoriesAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var command = LedgerSql.Command(context, """
            SELECT u.category_id, COALESCE(k.code, u.code), k.name, k.main_category_id, k.main_category_code, k.main_category_name FROM (
            SELECT category_id, min(category_code) AS code FROM (
              SELECT l.category_id, l.category_code FROM reporting.sales_document_lines l JOIN reporting.sales_documents d ON d.document_id = l.document_id
              WHERE d.organization_id = @org
              UNION ALL
              SELECT l.category_id, l.category_code FROM reporting.purchase_document_lines l JOIN reporting.purchase_documents d ON d.document_id = l.document_id
              WHERE d.organization_id = @org
              UNION ALL
              SELECT l.category_id, l.category_code FROM reporting.sales_order_lines l JOIN reporting.sales_orders o ON o.order_id = l.order_id
              WHERE o.organization_id = @org AND l.category_id IS NOT NULL
            ) c GROUP BY category_id) u
            LEFT JOIN reporting.inventory_categories k ON k.id = u.category_id AND k.organization_id = @org
            ORDER BY k.main_category_id IS NULL, k.main_category_sort_order, k.main_category_code, 2, 1
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        return await ListAsync(command, r => new ReportFormCategoryDto(r.GetGuid(0), r.GetString(1), Text(r, 2), Id(r, 3), Text(r, 4), Text(r, 5)), cancellationToken);
    }

    private static string SumOf(params string[] columns) => string.Join(", ", columns.Select(c => $"COALESCE(sum(sg * {c}), 0)"));

    private static SalesRegisterTotalsDto SalesTotals(DbDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9),
        r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.GetDecimal(15), r.GetDecimal(16), r.GetDecimal(17), r.GetDecimal(18),
        r.GetDecimal(19), r.GetDecimal(20));

    private static PurchaseRegisterTotalsDto PurchaseTotals(DbDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9),
        r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13));

    private DbCommand SalesCommand(Guid companyId, ReportScope scope, SalesRegisterFilter filter, string sql, int? offset = null, int? limit = null)
    {
        var command = Base(companyId, scope, sql, filter.From, filter.To, filter.Types, filter.CustomerId, offset, limit);
        LedgerSql.Add(command, "cats", NpgsqlDbType.Array | NpgsqlDbType.Uuid, filter.CategoryIds?.ToArray());
        return command;
    }

    private DbCommand PurchaseCommand(Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, string sql, int? offset = null, int? limit = null)
    {
        var command = Base(companyId, scope, sql, filter.From, filter.To, filter.Types, filter.PartyId, offset, limit);
        LedgerSql.Add(command, "kinds", NpgsqlDbType.Array | NpgsqlDbType.Text, filter.Kinds?.ToArray());
        LedgerSql.Add(command, "cats", NpgsqlDbType.Array | NpgsqlDbType.Uuid, filter.CategoryIds?.ToArray());
        return command;
    }

    private DbCommand Base(Guid companyId, ReportScope scope, string sql, DateOnly from, DateOnly to, IReadOnlyCollection<string> types, Guid? party, int? offset, int? limit)
    {
        var command = OperationalCommand.Create(context, scope, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "from", NpgsqlDbType.Date, from);
        LedgerSql.Add(command, "to", NpgsqlDbType.Date, to);
        LedgerSql.Add(command, "types", NpgsqlDbType.Array | NpgsqlDbType.Text, types.ToArray());
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, party);
        Page(command, offset, limit);
        return command;
    }

    private DbCommand OrderCommand(Guid companyId, ReportScope scope, OrderBookFilter filter, string sql, int? offset = null, int? limit = null)
    {
        var command = OperationalCommand.Create(context, scope, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, companyId);
        LedgerSql.Add(command, "asof", NpgsqlDbType.Date, filter.AsOf);
        LedgerSql.Add(command, "open", NpgsqlDbType.Array | NpgsqlDbType.Text, OrderBookStatuses.Open.ToArray());
        LedgerSql.Add(command, "statuses", NpgsqlDbType.Array | NpgsqlDbType.Text, filter.Statuses.ToArray());
        LedgerSql.Add(command, "karigar", NpgsqlDbType.Uuid, filter.KarigarId);
        LedgerSql.Add(command, "party", NpgsqlDbType.Uuid, filter.CustomerId);
        LedgerSql.Add(command, "overdue_only", NpgsqlDbType.Boolean, filter.OverdueOnly);
        LedgerSql.Add(command, "cats", NpgsqlDbType.Array | NpgsqlDbType.Uuid, filter.CategoryIds?.ToArray());
        Page(command, offset, limit);
        return command;
    }

    private static void Page(DbCommand command, int? offset, int? limit)
    {
        if (offset is { } o && limit is { } l)
        {
            LedgerSql.Add(command, "offset", NpgsqlDbType.Integer, o);
            LedgerSql.Add(command, "limit", NpgsqlDbType.Integer, l);
        }
    }

    private static async Task<T> SingleAsync<T>(DbCommand command, Func<DbDataReader, T> map, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            return map(reader);
        }
    }

    /// <summary>Runs a list query. The report forms read outside a report session, so the connection is opened here when needed.</summary>
    private async Task<IReadOnlyList<T>> ListAsync<T>(DbCommand command, Func<DbDataReader, T> map, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await LedgerSql.EnsureOpenAsync(context, cancellationToken);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<T>();
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(map(reader));
            }

            return rows;
        }
    }

    private static string? Text(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static Guid? Id(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetGuid(i);

    private static decimal? Dec(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);

    private static DateOnly? Date(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);

    private static DateTimeOffset? Time(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
}

/// <summary>
/// The only way to build report SQL on the operational projections (as <see cref="ReportCommand"/> for the ledger): every statement must
/// carry a <c>{scope:alias}</c> placeholder, replaced by <c>AND alias.unit_id = ANY(@scope_units)</c> for a branch-limited scope and removed
/// for a company-wide one – fail closed.
/// </summary>
internal static partial class OperationalCommand
{
    public static DbCommand Create(ReportingDbContext context, ReportScope scope, string sql)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!ScopePlaceholder().IsMatch(sql))
        {
            throw new InvalidOperationException("Report SQL on the operational tables must carry the branch scope placeholder {scope:alias}.");
        }

        if (!scope.CompanyWide && scope.UnitIds.Count == 0)
        {
            throw new InvalidOperationException("A branch-limited report scope without units cannot run.");
        }

        var command = LedgerSql.Command(context, ScopePlaceholder().Replace(sql, m => scope.CompanyWide ? string.Empty : $"AND {m.Groups[1].Value}.unit_id = ANY(@scope_units)"));
        if (!scope.CompanyWide)
        {
            LedgerSql.Add(command, "scope_units", NpgsqlDbType.Array | NpgsqlDbType.Uuid, scope.UnitIds.ToArray());
        }

        return command;
    }

    [GeneratedRegex(@"\{scope:([a-z_]+)\}")]
    private static partial Regex ScopePlaceholder();
}
