using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Inventory.Application;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Rates;

namespace Nexora.Inventory.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class InventoryOrganizationRepository(InventoryDbContext context) : IInventoryOrganizationRepository
{
    public Task<InventoryOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(InventoryOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(InventoryOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO inventory.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryOrganization>> ListSubtreeAsync(InventoryOrganization company, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (company.Path is not { } path)
        {
            return [company];
        }

        var escaped = path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
        return await context.Organizations.AsNoTracking().Where(o => o.Path != null && EF.Functions.Like(o.Path, escaped + "%", "\\")).ToListAsync(cancellationToken);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MasterRepository(InventoryDbContext context) : IMasterRepository
{
    public const int MaxDesigns = 1000;

    public async Task<IReadOnlyList<Metal>> ListMetalsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Metals.Where(m => m.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<Metal?> GetMetalAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Metals.FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.Id == id, cancellationToken);

    public void Add(Metal metal) => context.Metals.Add(metal);

    public async Task<IReadOnlyList<Purity>> ListPuritiesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Purities.Where(p => p.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<Purity?> GetPurityAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Purities.FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == id, cancellationToken);

    public void Add(Purity purity) => context.Purities.Add(purity);

    public async Task<IReadOnlyList<MainCategory>> ListMainCategoriesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.MainCategories.Where(c => c.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<MainCategory?> GetMainCategoryAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.MainCategories.FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.Id == id, cancellationToken);

    public void Add(MainCategory category) => context.MainCategories.Add(category);

    public async Task<IReadOnlyList<ItemCategory>> ListCategoriesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Categories.Where(c => c.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<ItemCategory?> GetCategoryAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Categories.FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.Id == id, cancellationToken);

    public void Add(ItemCategory category) => context.Categories.Add(category);

    public async Task<IReadOnlyList<Design>> ListDesignsAsync(Guid organizationId, string? search, bool activeOnly, int limit, CancellationToken cancellationToken)
    {
        var query = context.Designs.AsNoTracking().Where(d => d.OrganizationId == organizationId);
        query = activeOnly ? query.Where(d => d.Active) : query;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var escaped = search.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
            query = query.Where(d => EF.Functions.Like(d.Code.ToLower(), "%" + escaped + "%", "\\") || EF.Functions.Like(d.Name.ToLower(), "%" + escaped + "%", "\\"));
        }

        return await query.OrderBy(d => d.Code).Take(Math.Clamp(limit, 1, MaxDesigns)).ToListAsync(cancellationToken);
    }

    public Task<Design?> GetDesignAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Designs.FirstOrDefaultAsync(d => d.OrganizationId == organizationId && d.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> DesignCodesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.Designs.Where(d => d.OrganizationId == organizationId && ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Code, cancellationToken);

    public Task<bool> DesignCodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();
        return context.Designs.AnyAsync(d => d.OrganizationId == organizationId && d.Code.ToLower() == lower && (exceptId == null || d.Id != exceptId), cancellationToken);
    }

    public Task<bool> ActiveDesignsUseCategoryAsync(Guid categoryId, CancellationToken cancellationToken) =>
        context.Designs.AnyAsync(d => d.CategoryId == categoryId && d.Active, cancellationToken);

    public void Add(Design design) => context.Designs.Add(design);

    public async Task<long> NextDesignValueAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        // Row lock inside the caller's transaction (design §8.5); the row is created on first use.
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO inventory.design_code_sequences (organization_id, next_value) VALUES ({organizationId}, 1) ON CONFLICT DO NOTHING",
            cancellationToken);
        // Not composed (no SingleAsync): PostgreSQL does not accept an UPDATE ... RETURNING inside a sub-select.
        var values = await context.Database.SqlQuery<long>(
                $"UPDATE inventory.design_code_sequences SET next_value = next_value + 1 WHERE organization_id = {organizationId} RETURNING next_value - 1 AS \"Value\"")
            .ToListAsync(cancellationToken);
        return values.Single();
    }

    public Task<bool> PurityHasRatesAsync(Guid purityId, CancellationToken cancellationToken) =>
        context.BoardRates.AnyAsync(r => r.PurityId == purityId, cancellationToken);

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    public async Task<IInventoryTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfInventoryTransaction(context, transaction);
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(EfOutboxUnitOfWork<InventoryDbContext>.ConcurrencyConflictCode, "The record was changed by someone else. Reload it and try again.", ex);
        }
        catch (DbUpdateException ex) when (UniqueViolations.Translate(ex) is { } duplicate)
        {
            throw duplicate;
        }
    }
}

/// <summary>
/// A transaction this use case owns or the caller's (left to the caller). The outbox unit of work commits the open
/// transaction with the use case's last save, so <see cref="CommitAsync"/> commits only a transaction still open.
/// </summary>
internal sealed class EfInventoryTransaction(InventoryDbContext context, IDbContextTransaction? transaction) : IInventoryTransaction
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

/// <summary>Warehouses and locations; the data-scope query filter limits every read to the user's branches.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LocationRepository(InventoryDbContext context) : ILocationRepository
{
    public async Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Warehouses.Where(w => w.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<Warehouse?> GetWarehouseAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Warehouses.FirstOrDefaultAsync(w => w.OrganizationId == organizationId && w.Id == id, cancellationToken);

    public Task<bool> WarehouseCodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();

        // Codes are unique per company, across branches the user may not see (DataAccessScopes.md §1.2: uniqueness check).
        return context.Warehouses.IgnoreDataScope()
            .AnyAsync(w => w.OrganizationId == organizationId && w.Code.ToLower() == lower && (exceptId == null || w.Id != exceptId), cancellationToken);
    }

    public void Add(Warehouse warehouse) => context.Warehouses.Add(warehouse);

    public async Task<IReadOnlyList<Location>> ListLocationsAsync(Guid organizationId, Guid? warehouseId, CancellationToken cancellationToken)
    {
        var query = context.Locations.Where(l => l.OrganizationId == organizationId);
        query = warehouseId is { } id ? query.Where(l => l.WarehouseId == id) : query;
        return await query.ToListAsync(cancellationToken);
    }

    public Task<Location?> GetLocationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Locations.FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.Id == id, cancellationToken);

    public void Add(Location location) => context.Locations.Add(location);

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;
}

/// <summary>Board rates and locks (append-only; the triggers refuse any other change).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RateRepository(InventoryDbContext context) : IRateRepository
{
    public void Add(BoardRate rate) => context.BoardRates.Add(rate);

    public void Add(RateLock rateLock) => context.RateLocks.Add(rateLock);

    public async Task<IReadOnlyList<BoardRate>> ListActiveForDayAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken) =>
        await context.BoardRates.AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.RateDate == rateDate && r.Status == RateStatuses.Active)
            .OrderBy(r => r.EffectiveAt).ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> ManualPuritiesForDayAsync(Guid organizationId, Guid metalId, DateOnly rateDate, CancellationToken cancellationToken) =>
        (await context.BoardRates.AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.MetalId == metalId && r.RateDate == rateDate && r.Source == RateSources.Manual && r.Status != RateStatuses.Rejected)
            .Select(r => r.PurityId).Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();

    public async Task<IReadOnlyList<BoardRate>> ListEntryAsync(Guid entryId, CancellationToken cancellationToken) =>
        await context.BoardRates.Where(r => r.EntryId == entryId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BoardRate>> HistoryAsync(Guid organizationId, Guid? metalId, Guid? purityId, DateOnly from, DateOnly to, int limit, CancellationToken cancellationToken)
    {
        var query = context.BoardRates.AsNoTracking().Where(r => r.OrganizationId == organizationId && r.RateDate >= from && r.RateDate <= to);
        query = metalId is { } metal ? query.Where(r => r.MetalId == metal) : query;
        query = purityId is { } purity ? query.Where(r => r.PurityId == purity) : query;
        return await query.OrderByDescending(r => r.RateDate).ThenByDescending(r => r.EffectiveAt).ThenBy(r => r.Id).Take(limit).ToListAsync(cancellationToken);
    }

    public Task<RateLock?> FindLockAsync(string ownerType, Guid ownerId, Guid purityId, CancellationToken cancellationToken) =>
        context.RateLocks.AsNoTracking().FirstOrDefaultAsync(l => l.OwnerType == ownerType && l.OwnerId == ownerId && l.PurityId == purityId, cancellationToken);

    public Task<RateLock?> GetLockAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.RateLocks.AsNoTracking().FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.Id == id, cancellationToken);

    public Task<BoardRate?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.BoardRates.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);
}
