using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Sales.Application;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrganizationRepository(SalesDbContext context) : ISalesOrganizationRepository
{
    public Task<SalesOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(SalesOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(SalesOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO sales.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }

    public async Task<IReadOnlyList<SalesOrganization>> ListSubtreeAsync(SalesOrganization company, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (company.Path is not { } path)
        {
            return [company];
        }

        return await context.Organizations.AsNoTracking().Where(o => o.Path != null && EF.Functions.Like(o.Path, OrderRepository.Like(path) + "%", "\\")).ToListAsync(cancellationToken);
    }
}

/// <summary>
/// Sales orders. Reads go through the data-scope filter, except <see cref="GetAnyScopeAsync"/> and line lookups with <c>anyScope</c>
/// (consumers acting for the system).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OrderRepository(SalesDbContext context) : IOrderRepository
{
    public void Add(SalesOrder order) => context.Orders.Add(order);

    public Task<SalesOrder?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Orders.Include(o => o.Lines).Include(o => o.RateLocks).Include(o => o.Advances).AsSplitQuery()
            .FirstOrDefaultAsync(o => o.OrganizationId == organizationId && o.Id == id, cancellationToken);

    public Task<SalesOrder?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Orders.IgnoreDataScope().Include(o => o.Lines).Include(o => o.RateLocks).Include(o => o.Advances).AsSplitQuery().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    /// <summary>The order of a line: in the request's company and scope, or (anyScope) of any company, for consumers.</summary>
    public async Task<Guid?> OrderIdOfLineAsync(Guid organizationId, Guid lineId, bool anyScope, CancellationToken cancellationToken)
    {
        var orderId = await context.OrderLines.AsNoTracking().Where(l => l.Id == lineId).Select(l => (Guid?)l.OrderId).FirstOrDefaultAsync(cancellationToken);
        if (orderId is not { } id || anyScope)
        {
            return orderId;
        }

        // The order read applies the data scope and the company of the request.
        return await context.Orders.AsNoTracking().AnyAsync(o => o.Id == id && o.OrganizationId == organizationId, cancellationToken) ? id : null;
    }

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.sales_orders WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<SalesOrder> Items, int Total)> ListAsync(Guid organizationId, OrderListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Orders.AsNoTracking().Include(o => o.Lines).Include(o => o.RateLocks).AsSplitQuery().Where(o => o.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + Like(filter.Search.Trim()) + "%";
            query = query.Where(o => (o.Number != null && EF.Functions.ILike(o.Number, pattern, "\\")) || EF.Functions.ILike(o.CustomerName, pattern, "\\")
                || EF.Functions.ILike(o.CustomerCode, pattern, "\\") || EF.Functions.ILike(o.DraftRef, pattern, "\\")
                || (o.KarigarName != null && EF.Functions.ILike(o.KarigarName, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(o => o.Status == status) : query;
        query = filter.OrderType is { Length: > 0 } type ? query.Where(o => o.OrderType == type) : query;
        query = filter.RateOption is { Length: > 0 } rate ? query.Where(o => o.RateOption == rate) : query;
        query = filter.UnitId is { } unitId ? query.Where(o => o.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(o => o.CustomerId == customerId) : query;
        query = filter.KarigarId is { } karigarId ? query.Where(o => o.KarigarId == karigarId) : query;
        query = filter.From is { } from ? query.Where(o => o.BookingDate >= from) : query;
        query = filter.To is { } to ? query.Where(o => o.BookingDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(o => o.Number).ThenBy(o => o.Id),
            ("number", true) => query.OrderByDescending(o => o.Number).ThenByDescending(o => o.Id),
            ("customer", false) => query.OrderBy(o => o.CustomerName).ThenBy(o => o.Id),
            ("customer", true) => query.OrderByDescending(o => o.CustomerName).ThenByDescending(o => o.Id),
            ("status", false) => query.OrderBy(o => o.Status).ThenBy(o => o.Id),
            ("status", true) => query.OrderByDescending(o => o.Status).ThenByDescending(o => o.Id),
            ("promiseddate", false) => query.OrderBy(o => o.PromisedDate).ThenBy(o => o.CreatedAt),
            ("promiseddate", true) => query.OrderByDescending(o => o.PromisedDate).ThenByDescending(o => o.CreatedAt),
            ("esttotal", false) => query.OrderBy(o => o.EstTotal).ThenBy(o => o.Id),
            ("esttotal", true) => query.OrderByDescending(o => o.EstTotal).ThenByDescending(o => o.Id),
            ("bookingdate", false) => query.OrderBy(o => o.BookingDate).ThenBy(o => o.CreatedAt),
            _ => query.OrderByDescending(o => o.BookingDate).ThenByDescending(o => o.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void ExpectVersion(SalesOrder order, uint rowVersion)
    {
        var entry = context.Entry(order);
        entry.Property(o => o.RowVersion).OriginalValue = rowVersion;
        entry.Property(o => o.ModifiedAt).IsModified = true;
    }

    public async Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfSalesTransaction(context, transaction);
    }

    public Task<SalesOrder?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.Orders.IgnoreDataScope().Include(o => o.Lines).Include(o => o.RateLocks).Include(o => o.Advances).AsSplitQuery()
            .FirstOrDefaultAsync(o => o.ApprovalSubmissionId == submissionId, cancellationToken);

    public void AddAdvance(SalesOrderAdvance advance) => context.Advances.Add(advance);

    public void AddAccountingEvent(SalesAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public Task<SalesAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.AccountingEvents.FirstOrDefaultAsync(e => e.EventId == eventId, cancellationToken);

    public Task<SalesOrderAdvance?> GetAdvanceAnyScopeAsync(Guid advanceId, CancellationToken cancellationToken) =>
        context.Advances.FirstOrDefaultAsync(a => a.Id == advanceId, cancellationToken);

    public Task<SalesOrderAdvance?> FindAdvanceByNumberAsync(Guid organizationId, string number, CancellationToken cancellationToken) =>
        context.Advances.FirstOrDefaultAsync(a => a.OrganizationId == organizationId && a.Number == number, cancellationToken);

    public async Task LockAdvanceAsync(Guid advanceId, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.sales_order_advances WHERE id = {advanceId} FOR UPDATE").ToListAsync(cancellationToken);

    public void ClearChanges() => context.ChangeTracker.Clear();

    internal static string Like(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

/// <summary>
/// Sales invoices (§20). Reads go through the data-scope filter, except <see cref="GetAnyScopeAsync"/> and <see cref="GetBySubmissionAsync"/>
/// (consumers acting for the system).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class InvoiceRepository(SalesDbContext context) : IInvoiceRepository
{
    public void Add(SalesInvoice invoice) => context.Invoices.Add(invoice);

    public Task<SalesInvoice?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Invoices.Include(i => i.Lines).Include(i => i.Tenders).AsSplitQuery()
            .FirstOrDefaultAsync(i => i.OrganizationId == organizationId && i.Id == id, cancellationToken);

    public Task<SalesInvoice?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Invoices.IgnoreDataScope().Include(i => i.Lines).Include(i => i.Tenders).AsSplitQuery().FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public Task<SalesInvoice?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.Invoices.IgnoreDataScope().Include(i => i.Lines).Include(i => i.Tenders).AsSplitQuery()
            .FirstOrDefaultAsync(i => i.ApprovalSubmissionId == submissionId, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.sales_invoices WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<SalesInvoice> Items, int Total)> ListAsync(Guid organizationId, InvoiceListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Tenders).AsSplitQuery().Where(i => i.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(i => (i.Number != null && EF.Functions.ILike(i.Number, pattern, "\\")) || EF.Functions.ILike(i.CustomerName, pattern, "\\")
                || EF.Functions.ILike(i.CustomerCode, pattern, "\\") || EF.Functions.ILike(i.DraftRef, pattern, "\\")
                || (i.WalkInName != null && EF.Functions.ILike(i.WalkInName, pattern, "\\")) || i.Lines.Any(l => l.TagNo != null && EF.Functions.ILike(l.TagNo, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(i => i.Status == status) : query;
        query = filter.StockStatus is { Length: > 0 } stock ? query.Where(i => i.StockStatus == stock) : query;
        query = filter.UnitId is { } unitId ? query.Where(i => i.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(i => i.CustomerId == customerId) : query;
        query = filter.From is { } from ? query.Where(i => i.InvoiceDate >= from) : query;
        query = filter.To is { } to ? query.Where(i => i.InvoiceDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(i => i.Number).ThenBy(i => i.Id),
            ("number", true) => query.OrderByDescending(i => i.Number).ThenByDescending(i => i.Id),
            ("customer", false) => query.OrderBy(i => i.CustomerName).ThenBy(i => i.Id),
            ("customer", true) => query.OrderByDescending(i => i.CustomerName).ThenByDescending(i => i.Id),
            ("status", false) => query.OrderBy(i => i.Status).ThenBy(i => i.Id),
            ("status", true) => query.OrderByDescending(i => i.Status).ThenByDescending(i => i.Id),
            ("total", false) => query.OrderBy(i => i.Total).ThenBy(i => i.Id),
            ("total", true) => query.OrderByDescending(i => i.Total).ThenByDescending(i => i.Id),
            ("invoicedate", false) => query.OrderBy(i => i.InvoiceDate).ThenBy(i => i.CreatedAt),
            _ => query.OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public void ExpectVersion(SalesInvoice invoice, uint rowVersion)
    {
        var entry = context.Entry(invoice);
        entry.Property(i => i.RowVersion).OriginalValue = rowVersion;
        entry.Property(i => i.ModifiedAt).IsModified = true;
    }

    public async Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfSalesTransaction(context, transaction);
    }

    public void AddAccountingEvent(SalesAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public void ClearChanges() => context.ChangeTracker.Clear();
}

/// <summary>Gapless document numbers (§18.7): a row lock on the sequence row until the confirming transaction ends (D11).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class DocumentSequenceStore(SalesDbContext context) : IDocumentSequences
{
    public async Task<long> NextValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO sales.document_sequences (organization_id, document_type, scope_unit_id, year_id, next_value)
            VALUES ({organizationId}, {documentType}, {scopeUnitId}, {yearId}, 1) ON CONFLICT DO NOTHING
            """,
            cancellationToken);
        var values = await context.Database.SqlQuery<long>(
                $"""
                UPDATE sales.document_sequences SET next_value = next_value + 1
                WHERE organization_id = {organizationId} AND document_type = {documentType} AND scope_unit_id = {scopeUnitId} AND year_id = {yearId}
                RETURNING next_value - 1 AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return values.Single();
    }
}

internal sealed class EfSalesTransaction(SalesDbContext context, IDbContextTransaction? transaction) : ISalesTransaction
{
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (transaction is not null && context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
}
