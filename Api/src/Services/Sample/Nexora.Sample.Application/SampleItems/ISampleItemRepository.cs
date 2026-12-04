using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sample.Domain.SampleItems;

namespace Nexora.Sample.Application.SampleItems;

/// <summary>Persistence port for <see cref="SampleItem"/>. Implemented in the Infrastructure layer.</summary>
public interface ISampleItemRepository
{
    Task<SampleItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsByNameAsync(string name, CancellationToken cancellationToken);

    Task<PagedResult<SampleItemDto>> ListAsync(int pageNumber, int pageSize, CancellationToken cancellationToken);

    void Add(SampleItem item);
}
