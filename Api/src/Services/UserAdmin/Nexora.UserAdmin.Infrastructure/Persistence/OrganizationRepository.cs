using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>
/// Organisation module persistence; also serves other modules through <see cref="IOrganizationLookup"/>.
/// Public on purpose: Wolverine's generated handler code cannot reference internal types.
/// </summary>
public sealed class OrganizationRepository(UserAdminDbContext context) : IOrganizationRepository, IOrganizationLookup
{
    public Task<OrganizationUnitType?> GetTypeAsync(Guid id, CancellationToken cancellationToken) =>
        context.OrganizationUnitTypes.Include(t => t.AllowedParents).FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<OrganizationUnitType>> ListTypesAsync(CancellationToken cancellationToken) =>
        await context.OrganizationUnitTypes.Include(t => t.AllowedParents).ToListAsync(cancellationToken);

    public Task<bool> TypeCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        context.OrganizationUnitTypes.AnyAsync(t => t.Code.ToLower() == code.ToLowerInvariant(), cancellationToken);

    public Task<bool> IsTypeInUseAsync(Guid typeId, CancellationToken cancellationToken) =>
        context.OrganizationUnits.AnyAsync(u => u.TypeId == typeId, cancellationToken);

    public Task<bool> IsParentTypeInUseAsync(Guid typeId, Guid parentTypeId, CancellationToken cancellationToken) =>
        (from child in context.OrganizationUnits
         join parent in context.OrganizationUnits on child.ParentId equals parent.Id
         where child.TypeId == typeId && parent.TypeId == parentTypeId
         select child.Id).AnyAsync(cancellationToken);

    public void AddType(OrganizationUnitType type) => context.OrganizationUnitTypes.Add(type);

    public Task<OrganizationUnit?> GetUnitAsync(Guid id, CancellationToken cancellationToken) =>
        context.OrganizationUnits.Include(u => u.Addresses).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<OrganizationUnit?> GetUnitByCodeAsync(string code, CancellationToken cancellationToken) =>
        context.OrganizationUnits.FirstOrDefaultAsync(u => u.Code.ToLower() == code.ToLowerInvariant(), cancellationToken);

    public Task<bool> UnitCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        context.OrganizationUnits.AnyAsync(u => u.Code.ToLower() == code.ToLowerInvariant(), cancellationToken);

    public Task<bool> ActiveRootUnitExistsAsync(Guid? exceptUnitId, CancellationToken cancellationToken) =>
        context.OrganizationUnits.AnyAsync(
            u => u.ParentId == null && u.Active && u.Id != exceptUnitId,
            cancellationToken);

    public Task<bool> HasActiveChildrenAsync(Guid unitId, CancellationToken cancellationToken) =>
        context.OrganizationUnits.AnyAsync(u => u.ParentId == unitId && u.Active, cancellationToken);

    public async Task<IReadOnlyList<OrganizationUnitDto>> ListUnitsAsync(CancellationToken cancellationToken) =>
        await Project(context.OrganizationUnits.AsNoTracking(), UnitOrder.Path).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrganizationUnitDto>> ListChildrenAsync(Guid parentId, CancellationToken cancellationToken) =>
        await Project(context.OrganizationUnits.AsNoTracking().Where(u => u.ParentId == parentId), UnitOrder.Name).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrganizationUnitDto>> ListSubtreeAsync(OrganizationUnit root, bool includeInactive, CancellationToken cancellationToken)
    {
        var query = context.OrganizationUnits.AsNoTracking().Where(u => u.Path.StartsWith(root.Path));
        if (!includeInactive)
        {
            query = query.Where(u => u.Active);
        }

        return await Project(query, UnitOrder.Path).ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<OrganizationUnitDto>> SearchAsync(OrganizationSearch search, CancellationToken cancellationToken)
    {
        var query = context.OrganizationUnits.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            var pattern = "%" + EscapeLike(search.Text.Trim()) + "%";
            query = query.Where(u => EF.Functions.ILike(u.Code, pattern, "\\") || EF.Functions.ILike(u.Name, pattern, "\\"));
        }

        if (search.Active is { } active)
        {
            query = query.Where(u => u.Active == active);
        }

        if (!string.IsNullOrWhiteSpace(search.TypeCode))
        {
            var typeCode = search.TypeCode.Trim().ToLowerInvariant();
            query = query.Where(u => context.OrganizationUnitTypes.Any(t => t.Id == u.TypeId && t.Code.ToLower() == typeCode));
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await Project(query, UnitOrder.Code)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<OrganizationUnitDto>(items, search.PageNumber, search.PageSize, total);
    }

    public Task<OrganizationUnitDto?> GetUnitDtoAsync(Guid id, CancellationToken cancellationToken) =>
        Project(context.OrganizationUnits.AsNoTracking().Where(u => u.Id == id), UnitOrder.Code).FirstOrDefaultAsync(cancellationToken);

    public void AddUnit(OrganizationUnit unit) => context.OrganizationUnits.Add(unit);

    public async Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken) =>
        await context.Set<AddressType>().AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync(cancellationToken);

    public void RemoveAddresses(IEnumerable<Address> addresses) => context.Set<Address>().RemoveRange(addresses);

    public void MarkChanged(OrganizationUnit unit) => context.Entry(unit).State = EntityState.Modified;

    public Task<bool> IsActiveCurrencyAsync(string code, CancellationToken cancellationToken) =>
        context.Currencies.AnyAsync(c => c.Code == code && c.Active, cancellationToken);

    public async Task<IReadOnlyList<Currency>> ListCurrenciesAsync(bool activeOnly, CancellationToken cancellationToken) =>
        await context.Currencies.AsNoTracking().Where(c => !activeOnly || c.Active).OrderBy(c => c.Code).ToListAsync(cancellationToken);

    public void ExpectVersion(object aggregate, uint rowVersion) =>
        context.Entry(aggregate).Property(nameof(OrganizationUnit.RowVersion)).OriginalValue = rowVersion;

    public Task<OrganizationSummary?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
        Summaries(context.OrganizationUnits.Where(u => u.Code.ToLower() == code.ToLowerInvariant())).FirstOrDefaultAsync(cancellationToken);

    public Task<OrganizationSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Summaries(context.OrganizationUnits.Where(u => u.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<OrganizationNode>> ListSubtreeNodesAsync(Guid rootId, CancellationToken cancellationToken)
    {
        var rootPath = await context.OrganizationUnits.AsNoTracking().Where(u => u.Id == rootId).Select(u => u.Path).FirstOrDefaultAsync(cancellationToken);
        if (rootPath is null)
        {
            return [];
        }

        return await context.OrganizationUnits.AsNoTracking()
            .Where(u => u.Path.StartsWith(rootPath))
            .OrderBy(u => u.Path)
            .Select(u => new OrganizationNode(u.Id, u.ParentId, u.Code, u.Name, u.Path, u.Active))
            .ToListAsync(cancellationToken);
    }

    // Filters are applied before the projection: EF cannot translate predicates on a positional-record projection.
    private IQueryable<OrganizationSummary> Summaries(IQueryable<OrganizationUnit> units) =>
        from unit in units.AsNoTracking()
        join type in context.OrganizationUnitTypes on unit.TypeId equals type.Id
        select new OrganizationSummary(unit.Id, unit.Code, unit.Name, unit.Active, type.IsFinancialEntity);

    private enum UnitOrder
    {
        Code,
        Name,
        Path,
    }

    // Filtering and ordering happen on the entities, before the projection: EF cannot translate predicates or
    // ORDER BY on members of a positional-record projection.
    private IQueryable<OrganizationUnitDto> Project(IQueryable<OrganizationUnit> units, UnitOrder order) =>
        from unit in units
        join type in context.OrganizationUnitTypes on unit.TypeId equals type.Id
        orderby (order == UnitOrder.Name ? unit.Name : order == UnitOrder.Path ? unit.Path : unit.Code), unit.Code
        select new OrganizationUnitDto(
            unit.Id,
            unit.TypeId,
            type.Code,
            type.Name,
            type.IsFinancialEntity,
            unit.ParentId,
            unit.Code,
            unit.Name,
            unit.LegalName,
            unit.RegistrationNumber,
            unit.BaseCurrencyCode,
            unit.CurrencyLocked,
            unit.Addresses
                .OrderBy(l => context.Set<AddressType>().Where(t => t.Code == l.AddressTypeCode).Select(t => t.SortOrder).FirstOrDefault())
                .Select(l => new AddressDto(l.Address.Id, l.AddressTypeCode, l.Address.Line1, l.Address.Line2, l.Address.City, l.Address.Region, l.Address.PostalCode, l.Address.CountryCode))
                .ToList(),
            unit.Path,
            unit.Depth,
            unit.Active,
            unit.RowVersion,
            unit.CreatedAt,
            unit.CreatedBy,
            unit.ModifiedAt,
            unit.ModifiedBy);

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
