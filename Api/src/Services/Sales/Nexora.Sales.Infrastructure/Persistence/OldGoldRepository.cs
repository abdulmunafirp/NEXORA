using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Sales.Application;
using Nexora.Sales.Application.OldGold;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>
/// Old-gold receipts and the customer metal ledger (C14a). Reads go through the data-scope filter, except the <c>AnyScope</c> and submission
/// reads and the locked balance (consumers acting for the system). Posted rows and ledger rows are frozen by the guard triggers.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldRepository(SalesDbContext context, TimeProvider clock) : IOldGoldRepository
{
    public void Add(OldGoldReceipt receipt) => context.OldGoldReceipts.Add(receipt);

    public Task<OldGoldReceipt?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.OldGoldReceipts.Include(r => r.Lines).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<OldGoldReceipt?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.OldGoldReceipts.IgnoreDataScope().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<OldGoldReceipt?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.OldGoldReceipts.IgnoreDataScope().Include(r => r.Lines).FirstOrDefaultAsync(r => r.ApprovalSubmissionId == submissionId, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.old_gold_receipts WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<OldGoldReceipt> Items, int Total)> ListAsync(Guid organizationId, OldGoldListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.OldGoldReceipts.AsNoTracking().Include(r => r.Lines).Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(r => (r.Number != null && EF.Functions.ILike(r.Number, pattern, "\\")) || EF.Functions.ILike(r.DraftRef, pattern, "\\")
                || EF.Functions.ILike(r.CustomerName, pattern, "\\") || EF.Functions.ILike(r.CustomerCode, pattern, "\\")
                || (r.WalkInName != null && EF.Functions.ILike(r.WalkInName, pattern, "\\")) || (r.OrderNumber != null && EF.Functions.ILike(r.OrderNumber, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(r => r.Status == status) : query;
        query = filter.Settlement is { Length: > 0 } settlement ? query.Where(r => r.Settlement == settlement) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(r => r.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(r => r.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(r => r.CustomerId == customerId) : query;
        query = filter.From is { } from ? query.Where(r => r.ReceiptDate >= from) : query;
        query = filter.To is { } to ? query.Where(r => r.ReceiptDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(r => r.Number).ThenBy(r => r.Id),
            ("number", true) => query.OrderByDescending(r => r.Number).ThenByDescending(r => r.Id),
            ("customer", false) => query.OrderBy(r => r.CustomerName).ThenBy(r => r.Id),
            ("customer", true) => query.OrderByDescending(r => r.CustomerName).ThenByDescending(r => r.Id),
            ("status", false) => query.OrderBy(r => r.Status).ThenBy(r => r.Id),
            ("status", true) => query.OrderByDescending(r => r.Status).ThenByDescending(r => r.Id),
            ("value", false) => query.OrderBy(r => r.TotalValue).ThenBy(r => r.Id),
            ("value", true) => query.OrderByDescending(r => r.TotalValue).ThenByDescending(r => r.Id),
            ("date", false) => query.OrderBy(r => r.ReceiptDate).ThenBy(r => r.CreatedAt),
            _ => query.OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void ExpectVersion(OldGoldReceipt receipt, uint rowVersion)
    {
        var entry = context.Entry(receipt);
        entry.Property(nameof(OldGoldReceipt.RowVersion)).OriginalValue = rowVersion;
        entry.Property(nameof(OldGoldReceipt.ModifiedAt)).IsModified = true;
    }

    public async Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfSalesTransaction(context, transaction);
    }

    public void AddAccountingEvent(SalesAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public void ClearChanges() => context.ChangeTracker.Clear();

    /// <summary>Creates the row when missing (<c>ON CONFLICT DO NOTHING</c>), then locks it <c>FOR UPDATE</c> and loads it tracked.</summary>
    public async Task<CustomerMetalBalance> LockBalanceAsync(MetalBalanceKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        var newId = Guid.CreateVersion7();
        var now = clock.GetUtcNow();
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO sales.customer_metal_balances (id, organization_id, unit_id, customer_id, customer_name, customer_code, metal_id, metal_code, fine_weight, carried_value, updated_at)
            VALUES ({newId}, {key.OrganizationId}, {key.UnitId}, {key.CustomerId}, {key.CustomerName}, {key.CustomerCode}, {key.MetalId}, {key.MetalCode}, 0, 0, {now})
            ON CONFLICT (organization_id, unit_id, customer_id, metal_id) DO NOTHING
            """, cancellationToken);
        var id = (await context.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM sales.customer_metal_balances
            WHERE organization_id = {key.OrganizationId} AND unit_id = {key.UnitId} AND customer_id = {key.CustomerId} AND metal_id = {key.MetalId}
            FOR UPDATE
            """).ToListAsync(cancellationToken)).Single();
        var balance = await context.CustomerMetalBalances.IgnoreDataScope().FirstAsync(b => b.Id == id, cancellationToken);
        await context.Entry(balance).ReloadAsync(cancellationToken);
        return balance;
    }

    public void AddLedgerEntry(CustomerMetalLedgerEntry entry) => context.CustomerMetalLedger.Add(entry);

    public async Task<IReadOnlyList<CustomerMetalLedgerEntry>> LedgerOfSourceAsync(Guid sourceId, CancellationToken cancellationToken) =>
        await context.CustomerMetalLedger.IgnoreDataScope().AsNoTracking().Where(e => e.SourceId == sourceId).OrderBy(e => e.CreatedAt).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<CustomerMetalBalance> Items, int Total)> ListBalancesAsync(Guid organizationId, MetalBalanceFilter filter, int? limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.CustomerMetalBalances.AsNoTracking().Where(b => b.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(b => EF.Functions.ILike(b.CustomerName, pattern, "\\") || EF.Functions.ILike(b.CustomerCode, pattern, "\\"));
        }

        query = filter.UnitId is { } unitId ? query.Where(b => b.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(b => b.CustomerId == customerId) : query;
        query = filter.OpenOnly ? query.Where(b => b.FineWeight > 0) : query;
        var total = await query.CountAsync(cancellationToken);
        query = query.OrderBy(b => b.CustomerName).ThenBy(b => b.MetalCode).ThenBy(b => b.Id);
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public Task<CustomerMetalBalance?> GetBalanceAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.CustomerMetalBalances.AsNoTracking().FirstOrDefaultAsync(b => b.OrganizationId == organizationId && b.Id == id, cancellationToken);

    public async Task<IReadOnlyList<CustomerMetalBalance>> CustomerBalancesAsync(Guid organizationId, Guid unitId, Guid customerId, Guid? metalId,
        CancellationToken cancellationToken)
    {
        var query = context.CustomerMetalBalances.IgnoreDataScope().AsNoTracking()
            .Where(b => b.OrganizationId == organizationId && b.OrganizationUnitId == unitId && b.CustomerId == customerId);
        query = metalId is { } metal ? query.Where(b => b.MetalId == metal) : query;
        return await query.OrderBy(b => b.MetalCode).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> LinkedFineAsync(Guid organizationId, Guid orderId, CancellationToken cancellationToken) =>
        await context.OldGoldReceipts.IgnoreDataScope().AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.OrderId == orderId && r.Settlement == OldGoldSettlements.MetalCredit && r.Status == OldGoldStatuses.Posted)
            .GroupBy(r => r.MetalId).Select(g => new { MetalId = g.Key, Fine = g.Sum(r => r.CreditedFineWeight) })
            .ToDictionaryAsync(x => x.MetalId, x => x.Fine, cancellationToken);

    public async Task<IReadOnlyList<CustomerMetalLedgerEntry>> LedgerAsync(Guid balanceId, CancellationToken cancellationToken) =>
        await context.CustomerMetalLedger.AsNoTracking().Where(e => e.BalanceId == balanceId).OrderByDescending(e => e.CreatedAt).ToListAsync(cancellationToken);

    /// <summary>Cash PayOut receipts submitted or posted for the owner on the date (named: by customer; walk-in: by mobile), every branch.</summary>
    public async Task<decimal> CashPaidOutAsync(Guid organizationId, CashOwner owner, DateOnly date, Guid exceptId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var query = context.OldGoldReceipts.IgnoreDataScope().AsNoTracking().Where(r => r.OrganizationId == organizationId && r.Id != exceptId && r.ReceiptDate == date
            && r.Settlement == OldGoldSettlements.PayOut && r.PaymentMode == AdvanceModes.Cash
            && (r.Status == OldGoldStatuses.Submitted || r.Status == OldGoldStatuses.Posted));
        query = owner.IsWalkIn ? query.Where(r => r.IsWalkIn && r.WalkInMobile == owner.WalkInMobile) : query.Where(r => r.CustomerId == owner.CustomerId);
        var receipts = await query.SumAsync(r => r.TotalValue, cancellationToken);
        if (owner.IsWalkIn)
        {
            return receipts;
        }

        // C14b: cash balance returns (named customers only) count towards the same limit.
        var returns = await context.OldGoldReturns.IgnoreDataScope().AsNoTracking().Where(r => r.OrganizationId == organizationId && r.Id != exceptId
            && r.ReturnDate == date && r.CustomerId == owner.CustomerId && r.Mode == OldGoldReturnModes.Cash
            && (r.Status == OldGoldStatuses.Submitted || r.Status == OldGoldStatuses.Posted)).SumAsync(r => r.Amount, cancellationToken);
        return receipts + returns;
    }

    public void AddReturn(OldGoldReturn document) => context.OldGoldReturns.Add(document);

    public Task<OldGoldReturn?> GetReturnAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.OldGoldReturns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<OldGoldReturn?> GetReturnAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.OldGoldReturns.IgnoreDataScope().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<OldGoldReturn?> GetReturnBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.OldGoldReturns.IgnoreDataScope().Include(r => r.Lines).FirstOrDefaultAsync(r => r.ApprovalSubmissionId == submissionId, cancellationToken);

    public async Task LockReturnAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.old_gold_returns WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<OldGoldReturn> Items, int Total)> ListReturnsAsync(Guid organizationId, OldGoldReturnListFilter filter, int? limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.OldGoldReturns.AsNoTracking().Include(r => r.Lines).Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(r => (r.Number != null && EF.Functions.ILike(r.Number, pattern, "\\")) || EF.Functions.ILike(r.DraftRef, pattern, "\\")
                || EF.Functions.ILike(r.CustomerName, pattern, "\\") || EF.Functions.ILike(r.CustomerCode, pattern, "\\"));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(r => r.Status == status) : query;
        query = filter.Mode is { Length: > 0 } mode ? query.Where(r => r.Mode == mode) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(r => r.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(r => r.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(r => r.CustomerId == customerId) : query;
        query = filter.From is { } from ? query.Where(r => r.ReturnDate >= from) : query;
        query = filter.To is { } to ? query.Where(r => r.ReturnDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(r => r.Number).ThenBy(r => r.Id),
            ("number", true) => query.OrderByDescending(r => r.Number).ThenByDescending(r => r.Id),
            ("customer", false) => query.OrderBy(r => r.CustomerName).ThenBy(r => r.Id),
            ("customer", true) => query.OrderByDescending(r => r.CustomerName).ThenByDescending(r => r.Id),
            ("status", false) => query.OrderBy(r => r.Status).ThenBy(r => r.Id),
            ("status", true) => query.OrderByDescending(r => r.Status).ThenByDescending(r => r.Id),
            ("fine", false) => query.OrderBy(r => r.FineWeight).ThenBy(r => r.Id),
            ("fine", true) => query.OrderByDescending(r => r.FineWeight).ThenByDescending(r => r.Id),
            ("date", false) => query.OrderBy(r => r.ReturnDate).ThenBy(r => r.CreatedAt),
            _ => query.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void ExpectReturnVersion(OldGoldReturn document, uint rowVersion)
    {
        var entry = context.Entry(document);
        entry.Property(nameof(OldGoldReturn.RowVersion)).OriginalValue = rowVersion;
        entry.Property(nameof(OldGoldReturn.ModifiedAt)).IsModified = true;
    }

    public async Task<IReadOnlyList<CustomerMetalValueRow>> CarriedValuesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await context.CustomerMetalBalances.IgnoreDataScope().AsNoTracking().Where(b => b.OrganizationId == organizationId)
            .GroupBy(b => new { b.OrganizationUnitId, b.MetalId })
            .Select(g => new { g.Key.OrganizationUnitId, g.Key.MetalId, Fine = g.Sum(b => b.FineWeight), Carried = g.Sum(b => b.CarriedValue) })
            .ToListAsync(cancellationToken))
        .Select(r => new CustomerMetalValueRow(r.OrganizationUnitId, r.MetalId, r.Fine, r.Carried)).ToList();

    public async Task<bool> HasActivityAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.OldGoldReceipts.IgnoreDataScope().AnyAsync(r => r.OrganizationId == organizationId && r.PostedAt != null, cancellationToken)
        || await context.OldGoldReturns.IgnoreDataScope().AnyAsync(r => r.OrganizationId == organizationId && r.PostedAt != null, cancellationToken)
        || await context.CustomerMetalLedger.IgnoreDataScope().AnyAsync(e => e.OrganizationId == organizationId, cancellationToken)
        || await context.Invoices.IgnoreDataScope().AnyAsync(i => i.OrganizationId == organizationId && i.PostedAt != null
            && context.InvoiceTenders.IgnoreDataScope().Any(t => t.InvoiceId == i.Id && t.Mode == TenderModes.OldGold), cancellationToken);

    public Task<decimal> PendingReturnFineAsync(Guid organizationId, Guid unitId, Guid customerId, Guid metalId, Guid exceptId, CancellationToken cancellationToken) =>
        context.OldGoldReturns.IgnoreDataScope().AsNoTracking().Where(r => r.OrganizationId == organizationId && r.OrganizationUnitId == unitId && r.CustomerId == customerId
            && r.MetalId == metalId && r.Id != exceptId && r.Status == OldGoldStatuses.Submitted).SumAsync(r => r.FineWeight, cancellationToken);
}
