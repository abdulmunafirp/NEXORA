using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Sales.Application;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>
/// Sales returns / credit notes (§22.5–§22.6, C10b). Reads go through the data-scope filter, except the <c>AnyScope</c>, submission and
/// per-invoice reads (consumers acting for the system, and the checks of an invoice already in the user's scope). Posted rows are frozen by the
/// guard triggers.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnRepository(SalesDbContext context) : ISalesReturnRepository
{
    public void Add(SalesReturn salesReturn) => context.Returns.Add(salesReturn);

    public Task<SalesReturn?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Returns.Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery()
            .FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<SalesReturn?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Returns.IgnoreDataScope().Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<SalesReturn?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.Returns.IgnoreDataScope().Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery()
            .FirstOrDefaultAsync(r => r.ApprovalSubmissionId == submissionId, cancellationToken);

    public async Task<IReadOnlyList<SalesReturn>> ForInvoiceAsync(Guid invoiceId, Guid exceptId, CancellationToken cancellationToken) =>
        await context.Returns.IgnoreDataScope().AsNoTracking().Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery()
            .Where(r => r.InvoiceId == invoiceId && r.Id != exceptId).OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReturnedInvoiceLine>> ActiveLinesAsync(Guid invoiceId, Guid exceptId, CancellationToken cancellationToken) =>
        await context.Returns.IgnoreDataScope().AsNoTracking()
            .Where(r => r.InvoiceId == invoiceId && r.Id != exceptId
                && (r.Status == SalesReturnStatuses.Draft || r.Status == SalesReturnStatuses.Submitted || r.Status == SalesReturnStatuses.Posted))
            .SelectMany(r => r.Lines.Where(l => l.IsActive), (r, l) => new ReturnedInvoiceLine(l.InvoiceLineId, r.Id, r.Number ?? r.DraftRef, r.Status))
            .ToListAsync(cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.sales_returns WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<SalesReturn> Items, int Total)> ListAsync(Guid organizationId, SalesReturnListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Returns.AsNoTracking().Include(r => r.Lines).Include(r => r.Tenders).AsSplitQuery().Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(r => (r.Number != null && EF.Functions.ILike(r.Number, pattern, "\\")) || EF.Functions.ILike(r.DraftRef, pattern, "\\")
                || EF.Functions.ILike(r.InvoiceNumber, pattern, "\\") || EF.Functions.ILike(r.CustomerName, pattern, "\\") || EF.Functions.ILike(r.CustomerCode, pattern, "\\")
                || (r.WalkInName != null && EF.Functions.ILike(r.WalkInName, pattern, "\\")) || r.Lines.Any(l => EF.Functions.ILike(l.TagNo, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(r => r.Status == status) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(r => r.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(r => r.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(r => r.CustomerId == customerId) : query;
        query = filter.InvoiceId is { } invoiceId ? query.Where(r => r.InvoiceId == invoiceId) : query;
        query = filter.From is { } from ? query.Where(r => r.ReturnDate >= from) : query;
        query = filter.To is { } to ? query.Where(r => r.ReturnDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(r => r.Number).ThenBy(r => r.Id),
            ("number", true) => query.OrderByDescending(r => r.Number).ThenByDescending(r => r.Id),
            ("invoice", false) => query.OrderBy(r => r.InvoiceNumber).ThenBy(r => r.Id),
            ("invoice", true) => query.OrderByDescending(r => r.InvoiceNumber).ThenByDescending(r => r.Id),
            ("customer", false) => query.OrderBy(r => r.CustomerName).ThenBy(r => r.Id),
            ("customer", true) => query.OrderByDescending(r => r.CustomerName).ThenByDescending(r => r.Id),
            ("status", false) => query.OrderBy(r => r.Status).ThenBy(r => r.Id),
            ("status", true) => query.OrderByDescending(r => r.Status).ThenByDescending(r => r.Id),
            ("total", false) => query.OrderBy(r => r.Total).ThenBy(r => r.Id),
            ("total", true) => query.OrderByDescending(r => r.Total).ThenByDescending(r => r.Id),
            ("date", false) => query.OrderBy(r => r.ReturnDate).ThenBy(r => r.CreatedAt),
            _ => query.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void ExpectVersion(SalesReturn salesReturn, uint rowVersion)
    {
        var entry = context.Entry(salesReturn);
        entry.Property(nameof(SalesReturn.RowVersion)).OriginalValue = rowVersion;
        entry.Property(nameof(SalesReturn.ModifiedAt)).IsModified = true;
    }

    public async Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfSalesTransaction(context, transaction);
    }

    public void AddAccountingEvent(SalesAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public void ClearChanges() => context.ChangeTracker.Clear();
}
