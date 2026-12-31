using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Inventory.Application.Reconciliation;

namespace Nexora.Inventory.Infrastructure.Persistence;

/// <summary>
/// Phase 4 C11b (E-C11-6): the Inventory accounting source events (<c>stock_accounting_events</c>) with their stock documents,
/// posted stock documents needing accounting without an event, and the stock value facts (pieces, lots, metal pools) – read by
/// the Reporting reconciliation through gRPC <c>AccountingSourceLedger</c> and <c>StockValuation</c> (service token only).
/// Inventory documents are themselves the stock legs, so <see cref="StockLegsAsync"/> answers an empty list. Raw queries bypass
/// the data-scope filter on purpose: the gRPC frame admits service clients only and every statement filters by the company.
/// </summary>
/// <remarks>Column aliases are the snake_case form of the row types' property names. Public: Wolverine cannot reference internal types.</remarks>
public sealed class InventoryReconciliationReader(InventoryDbContext context) : IAccountingSourceReader, IStockValuationReader
{
    // Document types as Inventory sends them to the Engine (StockDocumentUseCases: Melt, StockSale, StockSaleReturn, else StockAdjustment).
    private const string DocumentType = "CASE d.document_type WHEN 'Melt' THEN 'Melt' WHEN 'Sale' THEN 'StockSale' WHEN 'SaleReturn' THEN 'StockSaleReturn' ELSE 'StockAdjustment' END";

    private const string Events = $"""
        SELECT e.event_id, e.event_code, {DocumentType} AS document_type, d.id AS document_id, d.number AS document_number, d.document_date, d.unit_id,
               e.status, e.journal_id, e.journal_number, e.reason_code, e.message, e.published_at
        FROM inventory.stock_accounting_events e
        LEFT JOIN inventory.stock_documents d ON d.id = e.document_id
        WHERE e.organization_id = @org
        """;

    // Pieces still held: every status except the gone ones (PieceStatuses.Gone).
    private const string Held = "('Sold', 'Melted', 'WrittenOff', 'ReturnedToSupplier')";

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
        await context.Database.SqlQueryRaw<DocumentWithoutEventRow>($"""
            SELECT {DocumentType} AS document_type, d.id AS document_id, d.number AS document_number, d.document_date, d.unit_id, d.accounting_status
            FROM inventory.stock_documents d
            WHERE d.organization_id = @org AND d.accounting_status <> 'NotRequired' AND d.document_date BETWEEN @from AND @to
              AND NOT EXISTS (SELECT 1 FROM inventory.stock_accounting_events e WHERE e.document_id = d.id)
            ORDER BY d.document_date, d.number
            """, ReconciliationSql.Org(organizationId), ReconciliationSql.Date("from", from), ReconciliationSql.Date("to", to)).ToListAsync(cancellationToken);

    public Task<IReadOnlyList<StockLegRow>> StockLegsAsync(Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StockLegRow>>([]);

    public async Task<IReadOnlyList<HeldValueRow>> PiecesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<HeldValueRow>($"""
            SELECT l.type AS location_type, c.code AS category_code, c.name AS category_name, sum(p.cost_total) AS value, count(*)::int AS items
            FROM inventory.stock_pieces p
            JOIN inventory.locations l ON l.id = p.location_id
            JOIN inventory.item_categories c ON c.id = p.category_id
            WHERE p.organization_id = @org AND p.status NOT IN {Held}
            GROUP BY l.type, c.code, c.name
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<HeldValueRow>> SpecificLotsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<HeldValueRow>("""
            SELECT l.type AS location_type, c.code AS category_code, c.name AS category_name, sum(s.open_cost) AS value, count(*)::int AS items
            FROM inventory.stock_lots s
            JOIN inventory.locations l ON l.id = s.location_id
            JOIN inventory.item_categories c ON c.id = s.category_id
            WHERE s.organization_id = @org AND s.valuation = 'Specific' AND s.status = 'Open'
            GROUP BY l.type, c.code, c.name
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AverageLotRow>> AverageLotsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<AverageLotRow>("""
            SELECT s.id AS lot_id, s.metal_id, l.type AS location_type, c.code AS category_code, c.name AS category_name, s.open_fine_weight
            FROM inventory.stock_lots s
            JOIN inventory.locations l ON l.id = s.location_id
            JOIN inventory.item_categories c ON c.id = s.category_id
            WHERE s.organization_id = @org AND s.valuation = 'Average' AND s.status = 'Open'
            ORDER BY s.id
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MetalPoolRow>> PoolsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<MetalPoolRow>("""
            SELECT p.metal_id, p.fine_weight, p.value FROM inventory.metal_cost_pools p WHERE p.organization_id = @org
            """, ReconciliationSql.Org(organizationId)).ToListAsync(cancellationToken);
}
