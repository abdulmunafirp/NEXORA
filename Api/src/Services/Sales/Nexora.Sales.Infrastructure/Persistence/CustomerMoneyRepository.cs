using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Sales.Application;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>
/// Customer receipts and refunds (§22, C10a). Reads go through the data-scope filter, except <see cref="GetAnyScopeAsync"/> and
/// <see cref="GetBySubmissionAsync"/> (consumers acting for the system). Posted rows are frozen by the guard triggers.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyRepository(SalesDbContext context) : ICustomerMoneyRepository
{
    public void Add(CustomerMoneyDocument document)
    {
        switch (document)
        {
            case CustomerReceipt receipt:
                context.Receipts.Add(receipt);
                break;
            case CustomerRefund refund:
                context.Refunds.Add(refund);
                break;
            default:
                throw new ArgumentException("Unknown customer money document.", nameof(document));
        }
    }

    public Task<CustomerReceipt?> GetReceiptAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Receipts.Include(r => r.Allocations).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public Task<CustomerRefund?> GetRefundAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Refunds.Include(r => r.Allocations).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public async Task<CustomerMoneyDocument?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        (CustomerMoneyDocument?)await context.Receipts.IgnoreDataScope().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
        ?? await context.Refunds.IgnoreDataScope().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<CustomerMoneyDocument?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        (CustomerMoneyDocument?)await context.Receipts.IgnoreDataScope().Include(r => r.Allocations)
            .FirstOrDefaultAsync(r => r.ApprovalSubmissionId == submissionId, cancellationToken)
        ?? await context.Refunds.IgnoreDataScope().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.ApprovalSubmissionId == submissionId, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.customer_receipts WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        if (found.Count == 0)
        {
            await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales.customer_refunds WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        }
    }

    public async Task<(IReadOnlyList<CustomerReceipt> Items, int Total)> ListReceiptsAsync(Guid organizationId, CustomerMoneyListFilter filter, int? limit,
        CancellationToken cancellationToken) =>
        await ListAsync(context.Receipts.AsNoTracking().Include(r => r.Allocations), organizationId, filter, limit, cancellationToken);

    public async Task<(IReadOnlyList<CustomerRefund> Items, int Total)> ListRefundsAsync(Guid organizationId, CustomerMoneyListFilter filter, int? limit,
        CancellationToken cancellationToken) =>
        await ListAsync(context.Refunds.AsNoTracking().Include(r => r.Allocations), organizationId, filter, limit, cancellationToken);

    public void ExpectVersion(CustomerMoneyDocument document, uint rowVersion)
    {
        var entry = context.Entry(document);
        entry.Property(nameof(CustomerMoneyDocument.RowVersion)).OriginalValue = rowVersion;
        entry.Property(nameof(CustomerMoneyDocument.ModifiedAt)).IsModified = true;
    }

    public async Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfSalesTransaction(context, transaction);
    }

    public void AddAccountingEvent(SalesAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public void ClearChanges() => context.ChangeTracker.Clear();

    private static async Task<(IReadOnlyList<T> Items, int Total)> ListAsync<T>(IQueryable<T> source, Guid organizationId, CustomerMoneyListFilter filter, int? limit,
        CancellationToken cancellationToken)
        where T : CustomerMoneyDocument
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = source.Where(d => d.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + OrderRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(d => (d.Number != null && EF.Functions.ILike(d.Number, pattern, "\\")) || EF.Functions.ILike(d.CustomerName, pattern, "\\")
                || EF.Functions.ILike(d.CustomerCode, pattern, "\\") || EF.Functions.ILike(d.DraftRef, pattern, "\\")
                || (d.Reference != null && EF.Functions.ILike(d.Reference, pattern, "\\")));
        }

        query = filter.Status is { Length: > 0 } status ? query.Where(d => d.Status == status) : query;
        query = filter.Mode is { Length: > 0 } mode ? query.Where(d => d.Mode == mode) : query;
        query = filter.UnitId is { } unitId ? query.Where(d => d.OrganizationUnitId == unitId) : query;
        query = filter.CustomerId is { } customerId ? query.Where(d => d.CustomerId == customerId) : query;
        query = filter.From is { } from ? query.Where(d => d.DocumentDate >= from) : query;
        query = filter.To is { } to ? query.Where(d => d.DocumentDate <= to) : query;
        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(d => d.Number).ThenBy(d => d.Id),
            ("number", true) => query.OrderByDescending(d => d.Number).ThenByDescending(d => d.Id),
            ("customer", false) => query.OrderBy(d => d.CustomerName).ThenBy(d => d.Id),
            ("customer", true) => query.OrderByDescending(d => d.CustomerName).ThenByDescending(d => d.Id),
            ("status", false) => query.OrderBy(d => d.Status).ThenBy(d => d.Id),
            ("status", true) => query.OrderByDescending(d => d.Status).ThenByDescending(d => d.Id),
            ("amount", false) => query.OrderBy(d => d.Amount).ThenBy(d => d.Id),
            ("amount", true) => query.OrderByDescending(d => d.Amount).ThenByDescending(d => d.Id),
            ("date", false) => query.OrderBy(d => d.DocumentDate).ThenBy(d => d.CreatedAt),
            _ => query.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }
}

/// <summary>
/// Reads of the sales controls (§4) across every branch (data scope ignored: a customer's cash of the day and credit are company-wide).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesControlData(SalesDbContext context) : ISalesControlData
{
    public async Task<decimal> CashOfDayAsync(Guid organizationId, CashOwner owner, DateOnly date, Guid exceptId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var invoices = context.Invoices.IgnoreDataScope().AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.InvoiceDate == date && i.Id != exceptId
                && (i.Status == SalesInvoiceStatuses.Posted || i.Status == SalesInvoiceStatuses.PendingApproval));
        invoices = owner.IsWalkIn
            ? invoices.Where(i => i.IsWalkIn && i.WalkInMobile == owner.WalkInMobile)
            : invoices.Where(i => !i.IsWalkIn && i.CustomerId == owner.CustomerId);
        var total = await invoices.SelectMany(i => i.Tenders).Where(t => t.Mode == AdvanceModes.Cash).SumAsync(t => (decimal?)t.Amount, cancellationToken) ?? 0m;
        if (owner.IsWalkIn)
        {
            return total;
        }

        total += await context.Advances.IgnoreDataScope().AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && a.AdvanceDate == date && a.Mode == AdvanceModes.Cash && a.Id != exceptId)
            .Join(context.Orders.IgnoreDataScope().Where(o => o.CustomerId == owner.CustomerId), a => a.OrderId, o => o.Id, (a, _) => a.Amount)
            .SumAsync(a => (decimal?)a, cancellationToken) ?? 0m;
        total += await context.Receipts.IgnoreDataScope().AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.CustomerId == owner.CustomerId && r.DocumentDate == date && r.Mode == AdvanceModes.Cash && r.Id != exceptId
                && (r.Status == CustomerMoneyStatuses.Submitted || r.Status == CustomerMoneyStatuses.Posted))
            .SumAsync(r => (decimal?)r.Amount, cancellationToken) ?? 0m;
        return total;
    }

    public async Task<decimal> PendingCreditAsync(Guid organizationId, Guid customerId, Guid exceptInvoiceId, CancellationToken cancellationToken) =>
        await context.Invoices.IgnoreDataScope().AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && !i.IsWalkIn && i.CustomerId == customerId && i.Id != exceptInvoiceId
                && i.Status == SalesInvoiceStatuses.Posted && i.AccountingStatus == SalesAccountingStatuses.Pending)
            .SelectMany(i => i.Tenders).Where(t => t.Mode == TenderModes.Credit)
            .SumAsync(t => (decimal?)t.Amount, cancellationToken) ?? 0m;
}

/// <summary>
/// Saves an audit record in a <b>new</b> service scope (as <c>OutboxDataScopeDenialRecorder</c>): the request's DbContext may track changes
/// of the refused document (row version stamp) that must never be committed.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class IsolatedAudit(IServiceScopeFactory scopes) : IIsolatedAudit
{
    public async Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuditPublisher>().RecordAsync(entry, cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
    }
}
