using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>
/// Phase 4 C11b (E-C11-4): the Sales accounting source events (<c>sales_accounting_events</c>, one row per event sent to the
/// Engine) with their documents, posted documents needing accounting without an event, and the stock legs of posted invoices
/// and returns (C14a: and old-gold receipts) – read by the Reporting reconciliation through gRPC <c>AccountingSourceLedger</c> (service token only).
/// Raw queries bypass the data-scope filter on purpose: the gRPC frame admits service clients only and every statement filters
/// by the requested company. Document types are the ones Sales sends to the Engine. A document whose stock leg is still Pending or
/// Failed is not listed as missing its event (check K lists it; a flow may publish its accounting event after the stock answer).
/// </summary>
/// <remarks>Column aliases are the snake_case form of the row types' property names. Public: Wolverine cannot reference internal types.</remarks>
public sealed class SalesAccountingSourceReader(SalesDbContext context) : IAccountingSourceReader
{
    private const string Events = """
        SELECT e.event_id, e.event_code,
               CASE e.event_code WHEN 'SALES_TAX_INVOICE_POSTED' THEN 'SalesInvoice' WHEN 'SALES_RETURN_POSTED' THEN 'SalesReturn'
                    WHEN 'CUSTOMER_RECEIPT_RECEIVED' THEN 'CustomerReceipt' WHEN 'CUSTOMER_REFUND_PAID' THEN 'CustomerRefund'
                    WHEN 'CUSTOMER_ADVANCE_RECEIVED' THEN 'SalesAdvance' WHEN 'SALES_ORDER_CANCELLED' THEN 'SalesOrderCancellation'
                    WHEN 'OLD_GOLD_RECEIVED' THEN 'OldGoldReceipt' WHEN 'OLD_GOLD_BALANCE_RETURNED' THEN 'OldGoldReturn' ELSE e.event_code END AS document_type,
               COALESCE(i.id, r.id, c.id, f.id, a.id, o.id, g.id, b.id) AS document_id,
               COALESCE(i.number, r.number, c.number, f.number, a.number, o.number, g.number, b.number) AS document_number,
               COALESCE(i.invoice_date, r.return_date, c.receipt_date, f.refund_date, a.advance_date, (o.cancelled_at AT TIME ZONE 'UTC')::date, g.receipt_date,
                        b.return_date) AS document_date,
               COALESCE(i.unit_id, r.unit_id, c.unit_id, f.unit_id, a.unit_id, o.unit_id, g.unit_id, b.unit_id) AS unit_id,
               e.status, e.journal_id, e.journal_number, e.reason_code, e.message, e.published_at
        FROM sales.sales_accounting_events e
        LEFT JOIN sales.sales_invoices i ON i.id = e.invoice_id AND e.event_code = 'SALES_TAX_INVOICE_POSTED'
        LEFT JOIN sales.sales_returns r ON r.id = e.return_id AND e.event_code = 'SALES_RETURN_POSTED'
        LEFT JOIN sales.customer_receipts c ON c.id = e.receipt_id AND e.event_code = 'CUSTOMER_RECEIPT_RECEIVED'
        LEFT JOIN sales.customer_refunds f ON f.id = e.refund_id AND e.event_code = 'CUSTOMER_REFUND_PAID'
        LEFT JOIN sales.sales_order_advances a ON a.id = e.advance_id AND e.event_code = 'CUSTOMER_ADVANCE_RECEIVED'
        LEFT JOIN sales.sales_orders o ON o.id = e.order_id AND e.event_code = 'SALES_ORDER_CANCELLED'
        LEFT JOIN sales.old_gold_receipts g ON g.id = e.old_gold_receipt_id AND e.event_code = 'OLD_GOLD_RECEIVED'
        LEFT JOIN sales.old_gold_returns b ON b.id = e.old_gold_return_id AND e.event_code = 'OLD_GOLD_BALANCE_RETURNED'
        WHERE e.organization_id = @org
        """;

    public async Task<IReadOnlyList<SourceEventRow>> ListEventsAsync(Guid organizationId, DateOnly from, DateOnly to, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<SourceEventRow>(
                $"SELECT * FROM ({Events}) s WHERE s.document_date BETWEEN @from AND @to AND (@after IS NULL OR s.event_id > @after) ORDER BY s.event_id LIMIT @limit",
                ReconciliationSql.Org(organizationId), ReconciliationSql.Date("from", from), ReconciliationSql.Date("to", to), ReconciliationSql.OptionalId("after", afterId), ReconciliationSql.Limit(limit))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SourceEventRow>> ListEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken) =>
        eventIds.Count == 0
            ? []
            : await context.Database.SqlQueryRaw<SourceEventRow>($"SELECT * FROM ({Events}) s WHERE s.event_id = ANY(@ids) ORDER BY s.event_id",
                ReconciliationSql.Org(organizationId), ReconciliationSql.Ids(eventIds)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DocumentWithoutEventRow>> DocumentsWithoutEventAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<DocumentWithoutEventRow>("""
            SELECT * FROM (
              SELECT 'SalesInvoice' AS document_type, d.id AS document_id, d.number AS document_number, d.invoice_date AS document_date, d.unit_id, d.accounting_status
              FROM sales.sales_invoices d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.invoice_id = d.id AND e.event_code = 'SALES_TAX_INVOICE_POSTED')
              UNION ALL
              SELECT 'SalesReturn', d.id, d.number, d.return_date, d.unit_id, d.accounting_status
              FROM sales.sales_returns d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.return_id = d.id AND e.event_code = 'SALES_RETURN_POSTED')
              UNION ALL
              SELECT 'CustomerReceipt', d.id, d.number, d.receipt_date, d.unit_id, d.accounting_status
              FROM sales.customer_receipts d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired'
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.receipt_id = d.id AND e.event_code = 'CUSTOMER_RECEIPT_RECEIVED')
              UNION ALL
              SELECT 'CustomerRefund', d.id, d.number, d.refund_date, d.unit_id, d.accounting_status
              FROM sales.customer_refunds d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired'
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.refund_id = d.id AND e.event_code = 'CUSTOMER_REFUND_PAID')
              UNION ALL
              SELECT 'SalesAdvance', d.id, d.number, d.advance_date, d.unit_id, d.accounting_status
              FROM sales.sales_order_advances d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired'
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.advance_id = d.id AND e.event_code = 'CUSTOMER_ADVANCE_RECEIVED')
              UNION ALL
              SELECT 'SalesOrderCancellation', d.id, d.number, COALESCE((d.cancelled_at AT TIME ZONE 'UTC')::date, d.booking_date), d.unit_id, d.accounting_status
              FROM sales.sales_orders d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired'
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.order_id = d.id AND e.event_code = 'SALES_ORDER_CANCELLED')
              UNION ALL
              SELECT 'OldGoldReceipt', d.id, d.number, d.receipt_date, d.unit_id, d.accounting_status
              FROM sales.old_gold_receipts d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.old_gold_receipt_id = d.id AND e.event_code = 'OLD_GOLD_RECEIVED')
              UNION ALL
              SELECT 'OldGoldReturn', d.id, d.number, d.return_date, d.unit_id, d.accounting_status
              FROM sales.old_gold_returns d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM sales.sales_accounting_events e WHERE e.old_gold_return_id = d.id AND e.event_code = 'OLD_GOLD_BALANCE_RETURNED')
            ) m WHERE m.document_date BETWEEN @from AND @to
            ORDER BY m.document_date, m.document_type, m.document_number
            """, ReconciliationSql.Org(organizationId), ReconciliationSql.Date("from", from), ReconciliationSql.Date("to", to)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockLegRow>> StockLegsAsync(Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<StockLegRow>("""
            SELECT * FROM (
              SELECT 'SalesInvoice' AS document_type, d.id AS document_id, d.number AS document_number, d.invoice_date AS document_date, d.unit_id,
                     d.stock_status, d.stock_message AS message, d.posted_at
              FROM sales.sales_invoices d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'SalesReturn', d.id, d.number, d.return_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM sales.sales_returns d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'OldGoldReceipt', d.id, d.number, d.receipt_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM sales.old_gold_receipts d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'OldGoldReturn', d.id, d.number, d.return_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM sales.old_gold_returns d WHERE d.organization_id = @org AND d.status = 'Posted' AND d.mode = 'Gold'
            ) l WHERE l.stock_status = 'Failed' OR (l.stock_status = 'Pending' AND l.posted_at < @older)
            ORDER BY l.posted_at, l.document_type, l.document_number
            """, ReconciliationSql.Org(organizationId), ReconciliationSql.Time("older", olderThan)).ToListAsync(cancellationToken);
}
