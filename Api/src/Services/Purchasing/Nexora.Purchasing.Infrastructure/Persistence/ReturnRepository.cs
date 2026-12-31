using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <summary>Purchase returns (§14.4); reads of a request follow the data scope.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnRepository(PurchasingDbContext context) : IReturnRepository
{
    public void Add(PurchaseReturn purchaseReturn) => context.Returns.Add(purchaseReturn);

    public Task<PurchaseReturn?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Returns.Include(r => r.Lines).AsSplitQuery().FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<PurchaseReturn?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Returns.IgnoreDataScope().Include(r => r.Lines).AsSplitQuery().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.purchase_returns WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<PurchaseReturn> Items, int Total)> ListAsync(Guid organizationId, ReturnListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Returns.AsNoTracking().Include(r => r.Lines).AsSplitQuery().Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(r => (r.Number != null && EF.Functions.ILike(r.Number, pattern, "\\")) || EF.Functions.ILike(r.PartyName, pattern, "\\")
                || EF.Functions.ILike(r.PartyCode, pattern, "\\") || EF.Functions.ILike(r.DraftRef, pattern, "\\") || EF.Functions.ILike(r.BillNumber, pattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = query.Where(r => r.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.StockStatus))
        {
            query = query.Where(r => r.StockStatus == filter.StockStatus);
        }

        if (filter.UnitId is { } unitId)
        {
            query = query.Where(r => r.OrganizationUnitId == unitId);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(r => r.PartyId == partyId);
        }

        if (filter.BillId is { } billId)
        {
            query = query.Where(r => r.BillId == billId);
        }

        if (filter.From is { } from)
        {
            query = query.Where(r => r.ReturnDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(r => r.ReturnDate <= to);
        }

        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(r => r.Number).ThenBy(r => r.Id),
            ("number", true) => query.OrderByDescending(r => r.Number).ThenByDescending(r => r.Id),
            ("party", false) => query.OrderBy(r => r.PartyName).ThenBy(r => r.Id),
            ("party", true) => query.OrderByDescending(r => r.PartyName).ThenByDescending(r => r.Id),
            ("amount", false) => query.OrderBy(r => r.TotalAmount).ThenBy(r => r.Id),
            ("amount", true) => query.OrderByDescending(r => r.TotalAmount).ThenByDescending(r => r.Id),
            ("status", false) => query.OrderBy(r => r.Status).ThenBy(r => r.Id),
            ("status", true) => query.OrderByDescending(r => r.Status).ThenByDescending(r => r.Id),
            ("returndate", false) => query.OrderBy(r => r.ReturnDate).ThenBy(r => r.CreatedAt),
            _ => query.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyDictionary<Guid, ReturnedShare>> ReturnedAsync(Guid billId, Guid exceptId, CancellationToken cancellationToken)
    {
        var rows = await context.ReturnLines.AsNoTracking()
            .Join(context.Returns.IgnoreDataScope(), l => l.ReturnId, r => r.Id, (l, r) => new { Line = l, Return = r })
            .Where(x => x.Return.BillId == billId && x.Return.Id != exceptId && x.Return.Status != BillStatuses.Cancelled && x.Return.Status != BillStatuses.Rejected)
            .GroupBy(x => x.Line.BillLineId)
            .Select(g => new
            {
                BillLineId = g.Key,
                Gross = g.Sum(x => x.Line.GrossWeight ?? 0m),
                Net = g.Sum(x => x.Line.NetWeight ?? 0m),
                Amount = g.Sum(x => x.Line.Amount),
                Cgst = g.Sum(x => x.Line.CgstAmount),
                Sgst = g.Sum(x => x.Line.SgstAmount),
                Utgst = g.Sum(x => x.Line.UtgstAmount),
                Igst = g.Sum(x => x.Line.IgstAmount),
                Cess = g.Sum(x => x.Line.CessAmount),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.BillLineId, r => new ReturnedShare(r.Gross, r.Net, r.Amount, r.Cgst, r.Sgst, r.Utgst, r.Igst, r.Cess));
    }

    public async Task<IReadOnlyList<PurchaseReturn>> ListForBillAsync(Guid billId, CancellationToken cancellationToken) =>
        await context.Returns.AsNoTracking().Where(r => r.BillId == billId).OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

    public void ExpectVersion(PurchaseReturn purchaseReturn, uint rowVersion) => context.Entry(purchaseReturn).Property(r => r.RowVersion).OriginalValue = rowVersion;

    public async Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfPurchasingTransaction(context, transaction);
    }

    public void ClearChanges() => context.ChangeTracker.Clear();
}
