using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

public sealed record ListMainCategories;

public sealed record MainCategoryInput(string Code, string Name, int SortOrder);

public sealed record CreateMainCategory(MainCategoryInput Category);

public sealed record UpdateMainCategory(Guid Id, MainCategoryInput Category, uint RowVersion);

public sealed record SetMainCategoryStatus(Guid Id, bool Active, uint RowVersion);

/// <summary>A main category; <c>Subcategories</c> counts its item categories (inactive included).</summary>
public sealed record MainCategoryDto(Guid Id, string Code, string Name, int SortOrder, int Subcategories, bool Active, uint RowVersion);

/// <summary>Main categories, the upper level of the item categories (InventoryMasters.md §1.10).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MainCategoryService(
    CompanyGuard guard, IMasterRepository repository, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public async Task<IReadOnlyList<MainCategoryDto>> ListAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var counts = (await repository.ListCategoriesAsync(company.Id, cancellationToken)).Where(c => c.MainCategoryId is not null).CountBy(c => c.MainCategoryId!.Value).ToDictionary();
        return (await repository.ListMainCategoriesAsync(company.Id, cancellationToken))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
            .Select(c => ToDto(c, counts.GetValueOrDefault(c.Id)))
            .ToList();
    }

    public Task<MainCategoryDto> CreateAsync(CreateMainCategory command, CancellationToken cancellationToken) => MasterErrors.RunAsync("mainCategory", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var category = MainCategory.Create(company.Id, command.Category.Code, command.Category.Name, command.Category.SortOrder);
        repository.Add(category);
        await SaveAsync(category, "created", null, cancellationToken);
        return ToDto(category, 0);
    });

    public Task<MainCategoryDto> UpdateAsync(UpdateMainCategory command, CancellationToken cancellationToken) => MasterErrors.RunAsync("mainCategory", async () =>
    {
        var (category, subcategories) = await LoadAsync(command.Id, command.RowVersion, cancellationToken);
        var before = Snapshot(category);
        category.Apply(command.Category.Code, command.Category.Name, command.Category.SortOrder);
        await publisher.PublishAsync(new MainCategoryChangedV1(category.Id, category.Code, category.Name, category.SortOrder) { OrganizationId = category.OrganizationId });
        await SaveAsync(category, "updated", before, cancellationToken);
        return ToDto(category, subcategories.Count);
    });

    public Task<MainCategoryDto> SetStatusAsync(SetMainCategoryStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("mainCategory", async () =>
    {
        var (category, subcategories) = await LoadAsync(command.Id, command.RowVersion, cancellationToken);
        if (!command.Active && category.Active && subcategories.Any(c => c.Active))
        {
            throw MasterErrors.Conflict(InventoryErrors.MainCategoryInUse, "Active subcategories belong to this main category: deactivate or move them first.");
        }

        var before = Snapshot(category);
        category.SetActive(command.Active);
        await SaveAsync(category, command.Active ? "reactivated" : "deactivated", before, cancellationToken);
        return ToDto(category, subcategories.Count);
    });

    private async Task<(MainCategory Category, IReadOnlyList<ItemCategory> Subcategories)> LoadAsync(Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var category = await repository.GetMainCategoryAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Main category", id);
        MasterErrors.ExpectVersion(repository.ExpectVersion, category, category.RowVersion, rowVersion, "main category");
        return (category, (await repository.ListCategoriesAsync(company.Id, cancellationToken)).Where(c => c.MainCategoryId == id).ToList());
    }

    private async Task SaveAsync(MainCategory category, string change, IReadOnlyDictionary<string, object?>? before, CancellationToken cancellationToken)
    {
        await audit.RecordAsync(
            InventoryAudit.Entry($"inventory.main-category.{change}", $"Main category {category.Code} {change}.", "MainCategory", category.Id, before, Snapshot(category)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static Dictionary<string, object?> Snapshot(MainCategory c) =>
        new() { ["code"] = c.Code, ["name"] = c.Name, ["sortOrder"] = c.SortOrder, ["active"] = c.Active };

    private static MainCategoryDto ToDto(MainCategory c, int subcategories) => new(c.Id, c.Code, c.Name, c.SortOrder, subcategories, c.Active, c.RowVersion);
}

public static class MainCategoryHandler
{
    public static Task<IReadOnlyList<MainCategoryDto>> Handle(ListMainCategories query, MainCategoryService service, CancellationToken cancellationToken) => service.ListAsync(cancellationToken);

    public static Task<MainCategoryDto> Handle(CreateMainCategory command, MainCategoryService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<MainCategoryDto> Handle(UpdateMainCategory command, MainCategoryService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<MainCategoryDto> Handle(SetMainCategoryStatus command, MainCategoryService service, CancellationToken cancellationToken) => service.SetStatusAsync(command, cancellationToken);
}
