using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Sample.Application.SampleItems;
using Nexora.Sample.Domain.SampleItems;

namespace Nexora.Sample.Infrastructure.Persistence;

/// <remarks>
/// Public on purpose: Wolverine's generated handler code constructs handler dependencies directly, and it cannot
/// reference internal types (service location is disabled). Every implementation a handler depends on must be public.
/// Every query is limited to the user's data scope by the DbContext's query filter (DataAccessScopes.md §1.2): records
/// outside it are not found (404), never disclosed.
/// </remarks>
public sealed class SampleItemRepository(SampleDbContext context) : ISampleItemRepository
{
    public Task<SampleItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.SampleItems.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    // IgnoreDataScope: item names are unique across the whole database (unique index), so the duplicate check must see
    // every row; otherwise a name used outside the user's scope would fail later with a database error. Only the fact
    // that the name exists is disclosed (409), never the record.
    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancellationToken) =>
        context.SampleItems.IgnoreDataScope().AnyAsync(item => item.Name == name, cancellationToken);

    public async Task<PagedResult<SampleItemDto>> ListAsync(int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.SampleItems.AsNoTracking();
        var totalCount = await query.LongCountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(item => item.CreatedAt)
            .Skip(PagingLimits.Skip(pageNumber, pageSize))
            .Take(pageSize)
            .Select(item => new SampleItemDto(
                item.Id,
                item.Name,
                item.Description,
                item.Status,
                item.OrganizationId,
                item.OrganizationUnitId,
                item.CreatedAt,
                item.CreatedBy,
                item.AcknowledgedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<SampleItemDto>(items, pageNumber, pageSize, totalCount);
    }

    public void Add(SampleItem item) => context.SampleItems.Add(item);
}
