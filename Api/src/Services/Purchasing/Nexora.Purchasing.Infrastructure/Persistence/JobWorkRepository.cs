using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.JobWork;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <summary>Job orders, karigar metal documents, job-work receipts, the karigar ledger and balances (§16); reads of a request follow the data scope.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobWorkRepository(PurchasingDbContext context) : IJobWorkRepository
{
    public void Add(JobOrder order) => context.JobOrders.Add(order);

    public void Add(KarigarMetalDocument document) => context.MetalDocuments.Add(document);

    public void Add(JobReceipt receipt) => context.JobReceipts.Add(receipt);

    public void Add(KarigarMetalLedgerEntry entry) => context.KarigarLedger.Add(entry);

    public Task<JobOrder?> GetOrderAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.JobOrders.Include(o => o.Lines).AsSplitQuery().FirstOrDefaultAsync(o => o.OrganizationId == organizationId && o.Id == id, cancellationToken);

    public Task<JobOrder?> GetOrderBySalesOrderAsync(Guid organizationId, Guid salesOrderId, CancellationToken cancellationToken) =>
        context.JobOrders.IgnoreDataScope().Include(o => o.Lines).AsSplitQuery()
            .FirstOrDefaultAsync(o => o.OrganizationId == organizationId && o.SalesOrderId == salesOrderId, cancellationToken);

    public Task<JobOrder?> GetOrderAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.JobOrders.IgnoreDataScope().Include(o => o.Lines).AsSplitQuery().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<KarigarMetalDocument?> GetMetalDocumentAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.MetalDocuments.Include(d => d.Lines).AsSplitQuery().FirstOrDefaultAsync(d => d.OrganizationId == organizationId && d.Id == id, cancellationToken);

    public Task<KarigarMetalDocument?> GetMetalDocumentAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.MetalDocuments.IgnoreDataScope().Include(d => d.Lines).AsSplitQuery().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<JobReceipt?> GetReceiptAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.JobReceipts.Include(r => r.Pieces).AsSplitQuery().FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<JobReceipt?> GetReceiptAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.JobReceipts.IgnoreDataScope().Include(r => r.Pieces).AsSplitQuery().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task LockOrderAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.job_orders WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task LockMetalDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.karigar_metal_documents WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task LockReceiptAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.job_receipts WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<KarigarMetalBalance> LockBalanceAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // Create the row when missing (another posting may create it at the same moment: ON CONFLICT), then lock it for this transaction.
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO purchasing.karigar_metal_balances (organization_id, unit_id, party_id, metal_id, fine_balance, owed_fine, owed_value, modified_at)
            VALUES ({organizationId}, {unitId}, {partyId}, {metalId}, 0, 0, 0, {at}) ON CONFLICT DO NOTHING
            """, cancellationToken);
        await context.Database.SqlQuery<Guid>(
            $"""
            SELECT party_id AS "Value" FROM purchasing.karigar_metal_balances
            WHERE organization_id = {organizationId} AND unit_id = {unitId} AND party_id = {partyId} AND metal_id = {metalId} FOR UPDATE
            """).ToListAsync(cancellationToken);
        var balance = await context.KarigarBalances.IgnoreDataScope()
            .FirstAsync(b => b.OrganizationId == organizationId && b.OrganizationUnitId == unitId && b.PartyId == partyId && b.MetalId == metalId, cancellationToken);
        await context.Entry(balance).ReloadAsync(cancellationToken);
        return balance;
    }

    public Task<KarigarMetalBalance?> FindBalanceAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, CancellationToken cancellationToken) =>
        context.KarigarBalances.FirstOrDefaultAsync(
            b => b.OrganizationId == organizationId && b.OrganizationUnitId == unitId && b.PartyId == partyId && b.MetalId == metalId, cancellationToken);

    public Task<bool> HasLiveReceiptsAsync(Guid orderId, CancellationToken cancellationToken) =>
        context.JobReceipts.IgnoreDataScope().AnyAsync(r => r.JobOrderId == orderId && r.Status != JobWorkDocumentStatuses.Cancelled, cancellationToken);

    public async Task<(IReadOnlyList<JobOrder> Items, int Total)> ListOrdersAsync(Guid organizationId, JobOrderListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.JobOrders.AsNoTracking().Include(o => o.Lines).AsSplitQuery().Where(o => o.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(o => (o.Number != null && EF.Functions.ILike(o.Number, pattern, "\\")) || EF.Functions.ILike(o.PartyName, pattern, "\\")
                || EF.Functions.ILike(o.PartyCode, pattern, "\\") || EF.Functions.ILike(o.DraftRef, pattern, "\\"));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(o => o.Status == status) : query;
        query = filter.UnitId is { } unitId ? query.Where(o => o.OrganizationUnitId == unitId) : query;
        query = filter.PartyId is { } partyId ? query.Where(o => o.PartyId == partyId) : query;
        query = filter.From is { } from ? query.Where(o => o.OrderDate >= from) : query;
        query = filter.To is { } to ? query.Where(o => o.OrderDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(o => o.Number).ThenBy(o => o.Id),
            ("number", true) => query.OrderByDescending(o => o.Number).ThenByDescending(o => o.Id),
            ("party", false) => query.OrderBy(o => o.PartyName).ThenBy(o => o.Id),
            ("party", true) => query.OrderByDescending(o => o.PartyName).ThenByDescending(o => o.Id),
            ("status", false) => query.OrderBy(o => o.Status).ThenBy(o => o.Id),
            ("status", true) => query.OrderByDescending(o => o.Status).ThenByDescending(o => o.Id),
            ("orderdate", false) => query.OrderBy(o => o.OrderDate).ThenBy(o => o.CreatedAt),
            _ => query.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.CreatedAt),
        };
        return (await Page(query, filter.Page, filter.PageSize, limit, cancellationToken), total);
    }

    public async Task<(IReadOnlyList<KarigarMetalDocument> Items, int Total)> ListMetalDocumentsAsync(
        Guid organizationId, MetalDocumentListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.MetalDocuments.AsNoTracking().Where(d => d.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(d => (d.Number != null && EF.Functions.ILike(d.Number, pattern, "\\")) || EF.Functions.ILike(d.PartyName, pattern, "\\")
                || EF.Functions.ILike(d.PartyCode, pattern, "\\") || EF.Functions.ILike(d.DraftRef, pattern, "\\")
                || (d.JobOrderNumber != null && EF.Functions.ILike(d.JobOrderNumber, pattern, "\\")));
        }

        query = filter.Kind is { Length: > 0 } kind ? query.Where(d => d.Kind == kind) : query;
        query = filter.Status is { Length: > 0 } status ? query.Where(d => d.Status == status) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(d => d.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(d => d.OrganizationUnitId == unitId) : query;
        query = filter.PartyId is { } partyId ? query.Where(d => d.PartyId == partyId) : query;
        query = filter.JobOrderId is { } orderId ? query.Where(d => d.JobOrderId == orderId) : query;
        query = filter.From is { } from ? query.Where(d => d.DocumentDate >= from) : query;
        query = filter.To is { } to ? query.Where(d => d.DocumentDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(d => d.Number).ThenBy(d => d.Id),
            ("number", true) => query.OrderByDescending(d => d.Number).ThenByDescending(d => d.Id),
            ("party", false) => query.OrderBy(d => d.PartyName).ThenBy(d => d.Id),
            ("party", true) => query.OrderByDescending(d => d.PartyName).ThenByDescending(d => d.Id),
            ("fine", false) => query.OrderBy(d => d.TotalFineWeight).ThenBy(d => d.Id),
            ("fine", true) => query.OrderByDescending(d => d.TotalFineWeight).ThenByDescending(d => d.Id),
            ("documentdate", false) => query.OrderBy(d => d.DocumentDate).ThenBy(d => d.CreatedAt),
            _ => query.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt),
        };
        return (await Page(query, filter.Page, filter.PageSize, limit, cancellationToken), total);
    }

    public async Task<(IReadOnlyList<JobReceipt> Items, int Total)> ListReceiptsAsync(Guid organizationId, JobReceiptListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.JobReceipts.AsNoTracking().Include(r => r.Pieces).AsSplitQuery().Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(r => (r.Number != null && EF.Functions.ILike(r.Number, pattern, "\\")) || EF.Functions.ILike(r.PartyName, pattern, "\\")
                || EF.Functions.ILike(r.PartyCode, pattern, "\\") || EF.Functions.ILike(r.DraftRef, pattern, "\\") || EF.Functions.ILike(r.JobOrderNumber, pattern, "\\")
                || (r.KarigarRef != null && EF.Functions.ILike(r.KarigarRef, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(r => r.Status == status) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(r => r.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(r => r.OrganizationUnitId == unitId) : query;
        query = filter.PartyId is { } partyId ? query.Where(r => r.PartyId == partyId) : query;
        query = filter.JobOrderId is { } orderId ? query.Where(r => r.JobOrderId == orderId) : query;
        query = filter.From is { } from ? query.Where(r => r.ReceiptDate >= from) : query;
        query = filter.To is { } to ? query.Where(r => r.ReceiptDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(r => r.Number).ThenBy(r => r.Id),
            ("number", true) => query.OrderByDescending(r => r.Number).ThenByDescending(r => r.Id),
            ("party", false) => query.OrderBy(r => r.PartyName).ThenBy(r => r.Id),
            ("party", true) => query.OrderByDescending(r => r.PartyName).ThenByDescending(r => r.Id),
            ("receiptdate", false) => query.OrderBy(r => r.ReceiptDate).ThenBy(r => r.CreatedAt),
            _ => query.OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.CreatedAt),
        };
        return (await Page(query, filter.Page, filter.PageSize, limit, cancellationToken), total);
    }

    public async Task<IReadOnlyList<KarigarMetalBalance>> ListBalancesAsync(Guid organizationId, Guid? unitId, Guid? partyId, Guid? metalId, CancellationToken cancellationToken)
    {
        var query = context.KarigarBalances.AsNoTracking().Where(b => b.OrganizationId == organizationId);
        query = unitId is { } u ? query.Where(b => b.OrganizationUnitId == u) : query;
        query = partyId is { } p ? query.Where(b => b.PartyId == p) : query;
        query = metalId is { } m ? query.Where(b => b.MetalId == m) : query;
        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<KarigarMetalLedgerEntry>> ListLedgerAsync(
        Guid organizationId, Guid partyId, Guid? unitId, Guid? metalId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = context.KarigarLedger.AsNoTracking().Where(e => e.OrganizationId == organizationId && e.PartyId == partyId);
        query = unitId is { } u ? query.Where(e => e.OrganizationUnitId == u) : query;
        query = metalId is { } m ? query.Where(e => e.MetalId == m) : query;
        query = from is { } f ? query.Where(e => e.EntryDate >= f) : query;
        query = to is { } t ? query.Where(e => e.EntryDate <= t) : query;
        return await query.OrderBy(e => e.EntryDate).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(cancellationToken);
    }

    public async Task<decimal> LedgerBalanceBeforeAsync(Guid organizationId, Guid partyId, Guid unitId, Guid metalId, DateOnly before, CancellationToken cancellationToken) =>
        await context.KarigarLedger.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.PartyId == partyId && e.OrganizationUnitId == unitId && e.MetalId == metalId && e.EntryDate < before)
            .SumAsync(e => e.DebitWeight - e.CreditWeight, cancellationToken);

    public void ExpectVersion(JobOrder order, uint rowVersion) => context.Entry(order).Property(o => o.RowVersion).OriginalValue = rowVersion;

    public void ExpectVersion(KarigarMetalDocument document, uint rowVersion) => context.Entry(document).Property(d => d.RowVersion).OriginalValue = rowVersion;

    public void ExpectVersion(JobReceipt receipt, uint rowVersion) => context.Entry(receipt).Property(r => r.RowVersion).OriginalValue = rowVersion;

    public async Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfPurchasingTransaction(context, transaction);
    }

    public void ClearChanges() => context.ChangeTracker.Clear();

    public void Add(MetalSettlement settlement) => context.MetalSettlements.Add(settlement);

    public Task<MetalSettlement?> GetSettlementAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.MetalSettlements.Include(s => s.Lines).AsSplitQuery().FirstOrDefaultAsync(s => s.OrganizationId == organizationId && s.Id == id, cancellationToken);

    public Task<MetalSettlement?> GetSettlementAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.MetalSettlements.IgnoreDataScope().Include(s => s.Lines).AsSplitQuery().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task LockSettlementAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.metal_settlements WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<MetalSettlement> Items, int Total)> ListSettlementsAsync(
        Guid organizationId, MetalSettlementListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.MetalSettlements.AsNoTracking().Where(s => s.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(s => (s.Number != null && EF.Functions.ILike(s.Number, pattern, "\\")) || EF.Functions.ILike(s.PartyName, pattern, "\\")
                || EF.Functions.ILike(s.PartyCode, pattern, "\\") || EF.Functions.ILike(s.DraftRef, pattern, "\\"));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(s => s.Status == status) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(s => s.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(s => s.OrganizationUnitId == unitId) : query;
        query = filter.PartyId is { } partyId ? query.Where(s => s.PartyId == partyId) : query;
        query = filter.MetalId is { } metalId ? query.Where(s => s.MetalId == metalId) : query;
        query = filter.From is { } from ? query.Where(s => s.SettlementDate >= from) : query;
        query = filter.To is { } to ? query.Where(s => s.SettlementDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(s => s.Number).ThenBy(s => s.Id),
            ("number", true) => query.OrderByDescending(s => s.Number).ThenByDescending(s => s.Id),
            ("party", false) => query.OrderBy(s => s.PartyName).ThenBy(s => s.Id),
            ("party", true) => query.OrderByDescending(s => s.PartyName).ThenByDescending(s => s.Id),
            ("fine", false) => query.OrderBy(s => s.TotalFineWeight).ThenBy(s => s.Id),
            ("fine", true) => query.OrderByDescending(s => s.TotalFineWeight).ThenByDescending(s => s.Id),
            ("settlementdate", false) => query.OrderBy(s => s.SettlementDate).ThenBy(s => s.CreatedAt),
            _ => query.OrderByDescending(s => s.SettlementDate).ThenByDescending(s => s.CreatedAt),
        };
        return (await Page(query, filter.Page, filter.PageSize, limit, cancellationToken), total);
    }

    public void ExpectVersion(MetalSettlement settlement, uint rowVersion) => context.Entry(settlement).Property(s => s.RowVersion).OriginalValue = rowVersion;

    private static async Task<IReadOnlyList<T>> Page<T>(IQueryable<T> query, int page, int pageSize, int? limit, CancellationToken cancellationToken) =>
        limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
}
