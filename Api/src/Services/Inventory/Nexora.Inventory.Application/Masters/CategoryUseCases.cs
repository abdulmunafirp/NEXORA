using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

public sealed record ListCategories;

public sealed record CategoryInput(
    string Code, string Name, string Kind, Guid? MetalId, Guid? PurityId, string MakingBasis, decimal MakingValue, decimal WastagePercent,
    decimal HallmarkCharge, bool HuidRequired, string? HsnCode, Guid? TaxCodeId, int SortOrder, Guid? MainCategoryId = null)
{
    public CategoryValues ToValues() =>
        new(Code, Name, Kind, MetalId, PurityId, MakingBasis, MakingValue, WastagePercent, HallmarkCharge, HuidRequired, HsnCode, TaxCodeId, SortOrder,
            MainCategoryId);
}

public sealed record CreateCategory(CategoryInput Category);

public sealed record UpdateCategory(Guid Id, CategoryInput Category, uint RowVersion);

public sealed record SetCategoryStatus(Guid Id, bool Active, uint RowVersion);

public sealed record CategoryDto(
    Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent,
    string MakingBasis, decimal MakingValue, decimal WastagePercent, decimal HallmarkCharge, bool HuidRequired, string? HsnCode, Guid? TaxCodeId,
    int SortOrder, bool Active, uint RowVersion, Guid? MainCategoryId, string? MainCategoryCode, string? MainCategoryName);

/// <summary>Item categories with their pricing, tax and hallmarking defaults (InventoryMasters.md §1.3).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CategoryService(
    CompanyGuard guard, IMasterRepository repository, ITaxCatalog taxCatalog, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
    IStockRepository stock)
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var lookup = await CategoryLookupData.LoadAsync(repository, company.Id, cancellationToken);
        return lookup.InOrder(await repository.ListCategoriesAsync(company.Id, cancellationToken)).Select(lookup.ToDto).ToList();
    }

    public Task<CategoryDto> CreateAsync(CreateCategory command, CancellationToken cancellationToken) => MasterErrors.RunAsync("category", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var category = ItemCategory.Create(company.Id, command.Category.ToValues());
        await CheckReferencesAsync(company.Id, category, null, cancellationToken);
        await CheckMainCategoryAsync(company.Id, category, null, cancellationToken);
        repository.Add(category);
        await RecordAsync(company.Id, category, CategoryChanges.Created, "inventory.category.created", null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await CategoryLookupData.LoadAsync(repository, company.Id, cancellationToken)).ToDto(category);
    });

    public Task<CategoryDto> UpdateAsync(UpdateCategory command, CancellationToken cancellationToken) => MasterErrors.RunAsync("category", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var category = await RequireAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, category, category.RowVersion, command.RowVersion, "category");
        var before = Snapshot(category);
        var previous = (category.MetalId, category.PurityId, category.HsnCode, category.TaxCodeId, category.Kind);
        var previousMain = category.MainCategoryId;
        category.Apply(command.Category.ToValues());
        await CheckReferencesAsync(company.Id, category, previous, cancellationToken);
        await CheckMainCategoryAsync(company.Id, category, previousMain, cancellationToken);
        await RecordAsync(company.Id, category, CategoryChanges.Updated, "inventory.category.updated", before, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await CategoryLookupData.LoadAsync(repository, company.Id, cancellationToken)).ToDto(category);
    });

    public Task<CategoryDto> SetStatusAsync(SetCategoryStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("category", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var category = await RequireAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, category, category.RowVersion, command.RowVersion, "category");
        if (!command.Active && category.Active && await repository.ActiveDesignsUseCategoryAsync(category.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.CategoryInUse, "Active designs use this category: deactivate or move them first.");
        }

        if (!command.Active && category.Active && await stock.CategoryHasStockAsync(category.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.CategoryInUse, "Pieces in stock or open lots use this category (StockManagement.md §1.14).");
        }

        if (command.Active && !category.Active)
        {
            // A reactivated category must still point at an active metal / purity and main category; tax codes are re-checked by the usage projection.
            await CheckReferencesAsync(company.Id, category, (null, null, category.HsnCode, category.TaxCodeId, category.Kind), cancellationToken);
            await CheckMainCategoryAsync(company.Id, category, null, cancellationToken);
        }

        var before = Snapshot(category);
        category.SetActive(command.Active);
        var change = command.Active ? CategoryChanges.Reactivated : CategoryChanges.Deactivated;
        await RecordAsync(company.Id, category, change, command.Active ? "inventory.category.reactivated" : "inventory.category.deactivated", before, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await CategoryLookupData.LoadAsync(repository, company.Id, cancellationToken)).ToDto(category);
    });

    /// <summary>Queues the change event and the audit record (both commit with the category).</summary>
    internal static async Task PublishAsync(
        IIntegrationEventPublisher publisher, IAuditPublisher audit, Guid organizationId, ItemCategory category, string change, string action,
        IReadOnlyDictionary<string, object?>? before, CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new ItemCategoryChangedV1(category.Id, category.Code, category.Kind, category.HsnCode, category.TaxCodeId, category.Active, change)
        {
            OrganizationId = organizationId,
        });
        var summary = $"Item category {category.Code} {change.ToLowerInvariant()}.";
        await audit.RecordAsync(InventoryAudit.Entry(action, summary, "ItemCategory", category.Id, before, Snapshot(category)), cancellationToken);
    }

    internal static IReadOnlyDictionary<string, object?> Snapshot(ItemCategory c) => new Dictionary<string, object?>
    {
        ["code"] = c.Code,
        ["name"] = c.Name,
        ["kind"] = c.Kind,
        ["metalId"] = c.MetalId,
        ["purityId"] = c.PurityId,
        ["makingBasis"] = c.MakingBasis,
        ["makingValue"] = InventoryFormat.Number(c.MakingValue),
        ["wastagePercent"] = InventoryFormat.Number(c.WastagePercent),
        ["hallmarkCharge"] = InventoryFormat.Number(c.HallmarkCharge),
        ["huidRequired"] = c.HuidRequired,
        ["hsnCode"] = c.HsnCode,
        ["taxCodeId"] = c.TaxCodeId,
        ["sortOrder"] = c.SortOrder,
        ["mainCategoryId"] = c.MainCategoryId,
        ["active"] = c.Active,
    };

    /// <summary>
    /// The metal / purity pair (same metal, both active) and the HSN / SAC and tax code (active in the company's tax
    /// configuration, matching kind). Only values that changed are re-checked, so an edit of the pricing does not need
    /// Accounting Configuration. Accounting Configuration unavailable → 503, nothing saved.
    /// </summary>
    internal static async Task CheckReferencesAsync(
        IMasterRepository repository, ITaxCatalog taxCatalog, Guid organizationId, ItemCategory category,
        (Guid? MetalId, Guid? PurityId, string? HsnCode, Guid? TaxCodeId, string Kind)? previous, CancellationToken cancellationToken)
    {
        if (category.MetalId is { } metalId && category.PurityId is { } purityId && (previous is null || previous.Value.MetalId != metalId || previous.Value.PurityId != purityId))
        {
            var metal = await repository.GetMetalAsync(organizationId, metalId, cancellationToken);
            var purity = await repository.GetPurityAsync(organizationId, purityId, cancellationToken);
            if (metal is not { Active: true } || purity is not { Active: true } || purity.MetalId != metal.Id)
            {
                throw InventoryValidation.Invalid(InventoryErrors.PurityInvalid, "purityId", "Choose an active metal and an active purity of that metal.");
            }
        }

        var kindChanged = previous is null || previous.Value.Kind != category.Kind;
        var checkHsn = category.HsnCode is not null && (kindChanged || !string.Equals(previous!.Value.HsnCode, category.HsnCode, StringComparison.Ordinal));
        var checkTax = category.TaxCodeId is not null && (kindChanged || previous!.Value.TaxCodeId != category.TaxCodeId);
        if (!checkHsn && !checkTax)
        {
            return;
        }

        var facts = await taxCatalog.GetAsync(organizationId, cancellationToken);
        if (checkHsn)
        {
            var hsn = facts.HsnCodes.FirstOrDefault(h => string.Equals(h.Code, category.HsnCode, StringComparison.Ordinal));
            var expected = TaxContractKinds.ClassificationFor(category.Kind);
            if (hsn is not { Active: true } || hsn.Kind != expected)
            {
                throw InventoryValidation.Invalid(InventoryErrors.HsnInvalid, "hsnCode", $"Choose an active {expected} code of the company's tax configuration.");
            }
        }

        if (checkTax)
        {
            var code = facts.Codes.FirstOrDefault(c => c.Id == category.TaxCodeId);
            var expected = TaxContractKinds.TaxCodeKindFor(category.Kind);
            if (code is not { Active: true } || code.Kind != expected)
            {
                throw InventoryValidation.Invalid(InventoryErrors.TaxCodeInvalid, "taxCodeId", $"Choose an active {expected} tax code of the company.");
            }
        }
    }

    private Task CheckReferencesAsync(
        Guid organizationId, ItemCategory category, (Guid? MetalId, Guid? PurityId, string? HsnCode, Guid? TaxCodeId, string Kind)? previous,
        CancellationToken cancellationToken) => CheckReferencesAsync(repository, taxCatalog, organizationId, category, previous, cancellationToken);

    private Task RecordAsync(Guid organizationId, ItemCategory category, string change, string action, IReadOnlyDictionary<string, object?>? before, CancellationToken cancellationToken) =>
        PublishAsync(publisher, audit, organizationId, category, change, action, before, cancellationToken);

    /// <summary>A newly chosen main category must be an active one of the company; an unchanged one is not checked again.</summary>
    private async Task CheckMainCategoryAsync(Guid organizationId, ItemCategory category, Guid? previous, CancellationToken cancellationToken)
    {
        if (category.MainCategoryId is { } id && id != previous && await repository.GetMainCategoryAsync(organizationId, id, cancellationToken) is not { Active: true })
        {
            throw InventoryValidation.Invalid(InventoryErrors.MainCategoryInvalid, "mainCategoryId", "Choose an active main category.");
        }
    }

    private async Task<ItemCategory> RequireAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetCategoryAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Item category", id);
}

/// <summary>Metals, purities and main categories of a company, to show codes and names instead of ids.</summary>
public sealed class CategoryLookupData
{
    private CategoryLookupData(IReadOnlyDictionary<Guid, Metal> metals, IReadOnlyDictionary<Guid, Purity> purities, IReadOnlyDictionary<Guid, MainCategory> mainCategories)
    {
        MainCategories = mainCategories;
        Metals = metals;
        Purities = purities;
    }

    public IReadOnlyDictionary<Guid, Metal> Metals { get; }

    public IReadOnlyDictionary<Guid, Purity> Purities { get; }

    public IReadOnlyDictionary<Guid, MainCategory> MainCategories { get; }

    /// <summary>By main category, then by the order of the subcategories; categories without a main category last.</summary>
    public IEnumerable<ItemCategory> InOrder(IEnumerable<ItemCategory> categories) => categories
        .Select(c => (Category: c, Main: c.MainCategoryId is { } id ? MainCategories.GetValueOrDefault(id) : null))
        .OrderBy(x => x.Main is null).ThenBy(x => x.Main?.SortOrder).ThenBy(x => x.Main?.Code, StringComparer.OrdinalIgnoreCase)
        .ThenBy(x => x.Category.SortOrder).ThenBy(x => x.Category.Code, StringComparer.OrdinalIgnoreCase)
        .Select(x => x.Category);

    public static async Task<CategoryLookupData> LoadAsync(IMasterRepository repository, Guid organizationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var metals = (await repository.ListMetalsAsync(organizationId, cancellationToken)).ToDictionary(m => m.Id);
        var purities = (await repository.ListPuritiesAsync(organizationId, cancellationToken)).ToDictionary(p => p.Id);
        var mainCategories = (await repository.ListMainCategoriesAsync(organizationId, cancellationToken)).ToDictionary(c => c.Id);
        return new CategoryLookupData(metals, purities, mainCategories);
    }

    public CategoryDto ToDto(ItemCategory c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var metal = c.MetalId is { } m ? Metals.GetValueOrDefault(m) : null;
        var purity = c.PurityId is { } p ? Purities.GetValueOrDefault(p) : null;
        var main = c.MainCategoryId is { } g ? MainCategories.GetValueOrDefault(g) : null;
        return new CategoryDto(
            c.Id, c.Code, c.Name, c.Kind, c.MetalId, metal?.Code, c.PurityId, purity?.Code, purity?.PurityPercent, c.MakingBasis, c.MakingValue, c.WastagePercent,
            c.HallmarkCharge, c.HuidRequired, c.HsnCode, c.TaxCodeId, c.SortOrder, c.Active, c.RowVersion, c.MainCategoryId, main?.Code, main?.Name);
    }
}

public static class CategoryHandler
{
    public static Task<IReadOnlyList<CategoryDto>> Handle(ListCategories query, CategoryService service, CancellationToken cancellationToken) => service.ListAsync(cancellationToken);

    public static Task<CategoryDto> Handle(CreateCategory command, CategoryService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<CategoryDto> Handle(UpdateCategory command, CategoryService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<CategoryDto> Handle(SetCategoryStatus command, CategoryService service, CancellationToken cancellationToken) =>
        service.SetStatusAsync(command, cancellationToken);
}

/// <summary>Categories of a company for the gRPC <c>CategoryLookup</c> (all when <paramref name="Ids"/> is empty; inactive included).</summary>
public sealed record LookupCategories(Guid OrganizationId, IReadOnlyList<Guid> Ids);

public static class LookupCategoriesHandler
{
    public static async Task<IReadOnlyList<CategoryDto>> Handle(LookupCategories query, CompanyGuard guard, IMasterRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        var lookup = await CategoryLookupData.LoadAsync(repository, company.Id, cancellationToken);
        return lookup.InOrder(await repository.ListCategoriesAsync(company.Id, cancellationToken))
            .Where(c => query.Ids.Count == 0 || query.Ids.Contains(c.Id))
            .Select(lookup.ToDto)
            .ToList();
    }
}
