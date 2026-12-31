using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PurchasingOrganizationRepository(PurchasingDbContext context) : IPurchasingOrganizationRepository
{
    public Task<PurchasingOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(PurchasingOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(PurchasingOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO purchasing.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }

    public async Task<IReadOnlyList<PurchasingOrganization>> ListSubtreeAsync(PurchasingOrganization company, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (company.Path is not { } path)
        {
            return [company];
        }

        return await context.Organizations.AsNoTracking().Where(o => o.Path != null && EF.Functions.Like(o.Path, BillRepository.Like(path) + "%", "\\")).ToListAsync(cancellationToken);
    }
}

/// <summary>
/// Supplier bills. Reads go through the data-scope filter, except <see cref="GetAnyScopeAsync"/> and the accounting events (consumers
/// acting for the system). The number sequence uses a raw SQL row lock inside the posting transaction.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillRepository(PurchasingDbContext context) : IBillRepository
{
    public void Add(PurchaseBill bill) => context.Bills.Add(bill);

    public void Add(PurchaseAccountingEvent accountingEvent) => context.AccountingEvents.Add(accountingEvent);

    public Task<PurchaseBill?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Bills.Include(b => b.Lines).AsSplitQuery().FirstOrDefaultAsync(b => b.OrganizationId == organizationId && b.Id == id, cancellationToken);

    public Task<PurchaseBill?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Bills.IgnoreDataScope().Include(b => b.Lines).AsSplitQuery().FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.purchase_bills WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<PurchaseBill> Items, int Total)> ListAsync(Guid organizationId, BillListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Bills.AsNoTracking().Include(b => b.Lines).AsSplitQuery().Where(b => b.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + Like(filter.Search.Trim()) + "%";
            query = query.Where(b => EF.Functions.ILike(b.SupplierBillNo, pattern, "\\") || (b.Number != null && EF.Functions.ILike(b.Number, pattern, "\\"))
                || EF.Functions.ILike(b.PartyName, pattern, "\\") || EF.Functions.ILike(b.PartyCode, pattern, "\\") || EF.Functions.ILike(b.DraftRef, pattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = query.Where(b => b.Status == filter.Status);
        }

        if (filter.UnitId is { } unitId)
        {
            query = query.Where(b => b.OrganizationUnitId == unitId);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(b => b.PartyId == partyId);
        }

        if (filter.From is { } from)
        {
            query = query.Where(b => b.BillDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(b => b.BillDate <= to);
        }

        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(b => b.Number).ThenBy(b => b.Id),
            ("number", true) => query.OrderByDescending(b => b.Number).ThenByDescending(b => b.Id),
            ("party", false) => query.OrderBy(b => b.PartyName).ThenBy(b => b.Id),
            ("party", true) => query.OrderByDescending(b => b.PartyName).ThenByDescending(b => b.Id),
            ("total", false) => query.OrderBy(b => b.TotalAmount).ThenBy(b => b.Id),
            ("total", true) => query.OrderByDescending(b => b.TotalAmount).ThenByDescending(b => b.Id),
            ("status", false) => query.OrderBy(b => b.Status).ThenBy(b => b.Id),
            ("status", true) => query.OrderByDescending(b => b.Status).ThenByDescending(b => b.Id),
            ("billdate", false) => query.OrderBy(b => b.BillDate).ThenBy(b => b.CreatedAt),
            _ => query.OrderByDescending(b => b.BillDate).ThenByDescending(b => b.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public Task<bool> SupplierBillNoExistsAsync(Guid organizationId, Guid partyId, Guid yearId, string key, Guid exceptId, CancellationToken cancellationToken) =>
        context.Bills.IgnoreDataScope().AnyAsync(b => b.OrganizationId == organizationId && b.PartyId == partyId && b.YearId == yearId && b.SupplierBillKey == key
            && b.Id != exceptId && b.Status != BillStatuses.Cancelled && b.Status != BillStatuses.Rejected, cancellationToken);

    public Task<PurchaseAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.AccountingEvents.IgnoreDataScope().FirstOrDefaultAsync(e => e.EventId == eventId, cancellationToken);

    public void ExpectVersion(PurchaseBill bill, uint rowVersion) => context.Entry(bill).Property(b => b.RowVersion).OriginalValue = rowVersion;

    public async Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfPurchasingTransaction(context, transaction);
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(Nexora.BuildingBlocks.Messaging.Outbox.EfOutboxUnitOfWork<PurchasingDbContext>.ConcurrencyConflictCode,
                "The record was changed by someone else. Reload it and try again.", ex);
        }
        catch (DbUpdateException ex) when (UniqueViolations.Translate(ex) is { } duplicate)
        {
            throw duplicate;
        }
    }

    public void ClearChanges() => context.ChangeTracker.Clear();

    internal static string Like(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

/// <summary>
/// Gapless document numbers (§14.5): a row lock on the sequence row until the posting transaction ends, so a rolled-back posting gives
/// its number back (D11).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class DocumentSequenceStore(PurchasingDbContext context) : IDocumentSequences
{
    public async Task<long> NextValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO purchasing.document_sequences (organization_id, document_type, scope_unit_id, year_id, next_value)
            VALUES ({organizationId}, {documentType}, {scopeUnitId}, {yearId}, 1) ON CONFLICT DO NOTHING
            """,
            cancellationToken);
        var values = await context.Database.SqlQuery<long>(
                $"""
                UPDATE purchasing.document_sequences SET next_value = next_value + 1
                WHERE organization_id = {organizationId} AND document_type = {documentType} AND scope_unit_id = {scopeUnitId} AND year_id = {yearId}
                RETURNING next_value - 1 AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return values.Single();
    }
}

/// <summary>
/// Supplier payments. Reads go through the data-scope filter, except <see cref="GetAnyScopeAsync"/> and the cash-limit sum (a limit
/// per party and day across all branches).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentRepository(PurchasingDbContext context) : IPaymentRepository
{
    public void Add(SupplierPayment payment) => context.Payments.Add(payment);

    public Task<SupplierPayment?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Payments.Include(p => p.Allocations).AsSplitQuery().FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == id, cancellationToken);

    public Task<SupplierPayment?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken) =>
        context.Payments.IgnoreDataScope().Include(p => p.Allocations).AsSplitQuery().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM purchasing.supplier_payments WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<SupplierPayment> Items, int Total)> ListAsync(Guid organizationId, PaymentListFilter filter, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = context.Payments.AsNoTracking().Include(p => p.Allocations).AsSplitQuery().Where(p => p.OrganizationId == organizationId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + BillRepository.Like(filter.Search.Trim()) + "%";
            query = query.Where(p => (p.Number != null && EF.Functions.ILike(p.Number, pattern, "\\")) || EF.Functions.ILike(p.PartyName, pattern, "\\")
                || EF.Functions.ILike(p.PartyCode, pattern, "\\") || EF.Functions.ILike(p.DraftRef, pattern, "\\")
                || (p.InstrumentNo != null && EF.Functions.ILike(p.InstrumentNo, pattern, "\\")));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = query.Where(p => p.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.AccountingStatus))
        {
            query = query.Where(p => p.AccountingStatus == filter.AccountingStatus);
        }

        if (!string.IsNullOrWhiteSpace(filter.Mode))
        {
            query = query.Where(p => p.Mode == filter.Mode);
        }

        if (filter.UnitId is { } unitId)
        {
            query = query.Where(p => p.OrganizationUnitId == unitId);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(p => p.PartyId == partyId);
        }

        if (filter.From is { } from)
        {
            query = query.Where(p => p.PaymentDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(p => p.PaymentDate <= to);
        }

        var total = await query.CountAsync(cancellationToken);
        query = (filter.SortBy?.ToLowerInvariant(), filter.Descending) switch
        {
            ("number", false) => query.OrderBy(p => p.Number).ThenBy(p => p.Id),
            ("number", true) => query.OrderByDescending(p => p.Number).ThenByDescending(p => p.Id),
            ("party", false) => query.OrderBy(p => p.PartyName).ThenBy(p => p.Id),
            ("party", true) => query.OrderByDescending(p => p.PartyName).ThenByDescending(p => p.Id),
            ("amount", false) => query.OrderBy(p => p.PaidAmount).ThenBy(p => p.Id),
            ("amount", true) => query.OrderByDescending(p => p.PaidAmount).ThenByDescending(p => p.Id),
            ("status", false) => query.OrderBy(p => p.Status).ThenBy(p => p.Id),
            ("status", true) => query.OrderByDescending(p => p.Status).ThenByDescending(p => p.Id),
            ("paymentdate", false) => query.OrderBy(p => p.PaymentDate).ThenBy(p => p.CreatedAt),
            _ => query.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.CreatedAt),
        };
        var items = limit is { } max
            ? await query.Take(max).ToListAsync(cancellationToken)
            : await query.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<decimal> CashPaidAsync(Guid organizationId, Guid partyId, DateOnly date, Guid exceptId, CancellationToken cancellationToken) =>
        await context.Payments.IgnoreDataScope()
            .Where(p => p.OrganizationId == organizationId && p.PartyId == partyId && p.PaymentDate == date && p.Mode == PaymentModes.Cash && p.Id != exceptId
                && (p.Status == BillStatuses.Submitted || p.Status == BillStatuses.Posted))
            .SumAsync(p => (decimal?)p.PaidAmount, cancellationToken) ?? 0m;

    public async Task<IReadOnlyDictionary<string, (Guid BillId, string SupplierBillNo)>> BillsByNumberAsync(
        Guid organizationId, Guid partyId, IReadOnlyCollection<string> numbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        if (numbers.Count == 0)
        {
            return new Dictionary<string, (Guid, string)>(StringComparer.Ordinal);
        }

        var rows = await context.Bills.IgnoreDataScope().AsNoTracking()
            .Where(b => b.OrganizationId == organizationId && b.PartyId == partyId && b.Number != null && numbers.Contains(b.Number))
            .Select(b => new { b.Id, Number = b.Number!, b.SupplierBillNo })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Number, r => (r.Id, r.SupplierBillNo), StringComparer.Ordinal);
    }

    public void ExpectVersion(SupplierPayment payment, uint rowVersion) => context.Entry(payment).Property(p => p.RowVersion).OriginalValue = rowVersion;

    public async Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfPurchasingTransaction(context, transaction);
    }

    public void ClearChanges() => context.ChangeTracker.Clear();
}

internal sealed class EfPurchasingTransaction(PurchasingDbContext context, IDbContextTransaction? transaction) : IPurchasingTransaction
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
