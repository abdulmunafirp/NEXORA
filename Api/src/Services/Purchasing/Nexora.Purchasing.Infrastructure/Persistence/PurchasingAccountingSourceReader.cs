using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Purchasing.Application.JobWork;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <summary>
/// Phase 4 C11b (E-C11-5): the Purchasing accounting source events (<c>purchase_accounting_events</c>) with their documents,
/// posted documents needing accounting without an event, the stock legs of posted bills, returns, metal documents, job receipts
/// and settlements, and the karigar balances – read by the Reporting reconciliation through gRPC <c>AccountingSourceLedger</c>
/// and <c>JobWorkLedger</c> (service token only). Raw queries bypass the data-scope filter on purpose: the gRPC frame admits
/// service clients only and every statement filters by the requested company. A document whose stock leg is still Pending or
/// Failed is not listed as missing its event (check K lists it; settlements and returns publish their event after the stock answer).
/// </summary>
/// <remarks>Column aliases are the snake_case form of the row types' property names. Public: Wolverine cannot reference internal types.</remarks>
public sealed class PurchasingAccountingSourceReader(PurchasingDbContext context) : IAccountingSourceReader, IJobWorkLedgerReader
{
    private const string Events = """
        SELECT e.event_id, e.event_code,
               CASE WHEN e.bill_id IS NOT NULL THEN 'SupplierBill' WHEN e.payment_id IS NOT NULL THEN 'SupplierPayment'
                    WHEN e.return_id IS NOT NULL THEN 'PurchaseReturn' WHEN e.job_receipt_id IS NOT NULL THEN 'JobReceipt'
                    WHEN m.kind = 'Return' THEN 'MetalReturn' WHEN e.metal_document_id IS NOT NULL THEN 'MetalIssue'
                    WHEN e.settlement_id IS NOT NULL THEN 'MetalSettlement' ELSE e.event_code END AS document_type,
               COALESCE(b.id, p.id, r.id, j.id, m.id, s.id) AS document_id,
               COALESCE(b.number, p.number, r.number, j.number, m.number, s.number) AS document_number,
               COALESCE(b.bill_date, p.payment_date, r.return_date, j.receipt_date, m.document_date, s.settlement_date) AS document_date,
               COALESCE(b.unit_id, p.unit_id, r.unit_id, j.unit_id, m.unit_id, s.unit_id) AS unit_id,
               e.status, e.journal_id, e.journal_number, e.reason_code, e.message, e.published_at
        FROM purchasing.purchase_accounting_events e
        LEFT JOIN purchasing.purchase_bills b ON b.id = e.bill_id
        LEFT JOIN purchasing.supplier_payments p ON p.id = e.payment_id
        LEFT JOIN purchasing.purchase_returns r ON r.id = e.return_id
        LEFT JOIN purchasing.job_receipts j ON j.id = e.job_receipt_id
        LEFT JOIN purchasing.karigar_metal_documents m ON m.id = e.metal_document_id
        LEFT JOIN purchasing.metal_settlements s ON s.id = e.settlement_id
        WHERE e.organization_id = @org
        """;

    public async Task<IReadOnlyList<SourceEventRow>> ListEventsAsync(Guid organizationId, DateOnly from, DateOnly to, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<SourceEventRow>(
                $"SELECT * FROM ({Events}) s WHERE s.document_date BETWEEN @from AND @to AND (@after IS NULL OR s.event_id > @after) ORDER BY s.event_id LIMIT @limit",
                ReconciliationSql.Org(organizationId), ReconciliationSql.Date("from", from), ReconciliationSql.Date("to", to), ReconciliationSql.OptionalId("after", afterId),
                ReconciliationSql.Limit(limit))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SourceEventRow>> ListEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken) =>
        eventIds.Count == 0
            ? []
            : await context.Database.SqlQueryRaw<SourceEventRow>($"SELECT * FROM ({Events}) s WHERE s.event_id = ANY(@ids) ORDER BY s.event_id",
                ReconciliationSql.Org(organizationId), ReconciliationSql.Ids(eventIds)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DocumentWithoutEventRow>> DocumentsWithoutEventAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<DocumentWithoutEventRow>("""
            SELECT * FROM (
              SELECT 'SupplierBill' AS document_type, d.id AS document_id, d.number AS document_number, d.bill_date AS document_date, d.unit_id, d.accounting_status
              FROM purchasing.purchase_bills d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.bill_id = d.id)
              UNION ALL
              SELECT 'SupplierPayment', d.id, d.number, d.payment_date, d.unit_id, d.accounting_status
              FROM purchasing.supplier_payments d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired'
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.payment_id = d.id)
              UNION ALL
              SELECT 'PurchaseReturn', d.id, d.number, d.return_date, d.unit_id, d.accounting_status
              FROM purchasing.purchase_returns d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.return_id = d.id)
              UNION ALL
              SELECT 'JobReceipt', d.id, d.number, d.receipt_date, d.unit_id, d.accounting_status
              FROM purchasing.job_receipts d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.job_receipt_id = d.id)
              UNION ALL
              SELECT CASE d.kind WHEN 'Return' THEN 'MetalReturn' ELSE 'MetalIssue' END, d.id, d.number, d.document_date, d.unit_id, d.accounting_status
              FROM purchasing.karigar_metal_documents d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.metal_document_id = d.id)
              UNION ALL
              SELECT 'MetalSettlement', d.id, d.number, d.settlement_date, d.unit_id, d.accounting_status
              FROM purchasing.metal_settlements d WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.stock_status NOT IN ('Pending', 'Failed')
                AND NOT EXISTS (SELECT 1 FROM purchasing.purchase_accounting_events e WHERE e.settlement_id = d.id)
            ) m WHERE m.document_date BETWEEN @from AND @to
            ORDER BY m.document_date, m.document_type, m.document_number
            """, ReconciliationSql.Org(organizationId), ReconciliationSql.Date("from", from), ReconciliationSql.Date("to", to)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockLegRow>> StockLegsAsync(Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<StockLegRow>("""
            SELECT * FROM (
              SELECT 'SupplierBill' AS document_type, d.id AS document_id, d.number AS document_number, d.bill_date AS document_date, d.unit_id,
                     d.stock_status, NULL::varchar AS message, d.posted_at
              FROM purchasing.purchase_bills d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'PurchaseReturn', d.id, d.number, d.return_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM purchasing.purchase_returns d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'JobReceipt', d.id, d.number, d.receipt_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM purchasing.job_receipts d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT CASE d.kind WHEN 'Return' THEN 'MetalReturn' ELSE 'MetalIssue' END, d.id, d.number, d.document_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM purchasing.karigar_metal_documents d WHERE d.organization_id = @org AND d.status = 'Posted'
              UNION ALL
              SELECT 'MetalSettlement', d.id, d.number, d.settlement_date, d.unit_id, d.stock_status, d.stock_message, d.posted_at
              FROM purchasing.metal_settlements d WHERE d.organization_id = @org AND d.status = 'Posted'
            ) l WHERE l.stock_status = 'Failed' OR (l.stock_status = 'Pending' AND l.posted_at < @older)
            ORDER BY l.posted_at, l.document_type, l.document_number
            """, ReconciliationSql.Org(organizationId), ReconciliationSql.Time("older", olderThan)).ToListAsync(cancellationToken);

    /// <summary>Σ <c>karigar_metal_balances.owed_value</c> per branch and metal (rows with a zero total are left out).</summary>
    public async Task<IReadOnlyList<OwedValueRow>> OwedValuesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<OwedValueRow>("""
            SELECT b.unit_id, b.metal_id, sum(b.owed_value) AS owed_value
            FROM purchasing.karigar_metal_balances b
            WHERE b.organization_id = @org
            GROUP BY b.unit_id, b.metal_id
            HAVING sum(b.owed_value) <> 0
            ORDER BY b.unit_id, b.metal_id
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);

    /// <summary>Per karigar with posted job receipts: charges accrued (making + stone + hallmark) and service charges of posted bills.</summary>
    public async Task<IReadOnlyList<KarigarChargesRow>> KarigarChargesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<KarigarChargesRow>("""
            WITH accrued AS (
                SELECT r.party_id, max(r.party_code) AS party_code, max(r.party_name) AS party_name,
                       sum(r.making_amount + r.stone_amount + r.hallmark_amount) AS accrued
                FROM purchasing.job_receipts r
                WHERE r.organization_id = @org AND r.status = 'Posted'
                GROUP BY r.party_id),
            billed AS (
                SELECT b.party_id, sum(l.amount) AS billed
                FROM purchasing.purchase_bills b
                JOIN purchasing.purchase_bill_lines l ON l.bill_id = b.id
                WHERE b.organization_id = @org AND b.status = 'Posted' AND l.line_kind = 'Service'
                GROUP BY b.party_id)
            SELECT a.party_id, a.party_code, a.party_name, a.accrued, COALESCE(bl.billed, 0) AS billed
            FROM accrued a LEFT JOIN billed bl ON bl.party_id = a.party_id
            ORDER BY a.party_code, a.party_id
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);
}
