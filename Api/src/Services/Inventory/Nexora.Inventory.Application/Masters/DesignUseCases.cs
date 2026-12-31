using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

/// <summary>Designs of the company; <paramref name="Search"/> matches code or name, <paramref name="ActiveOnly"/> for the type-ahead.</summary>
public sealed record ListDesigns(string? Search, bool ActiveOnly, int Limit);

public sealed record DesignInput(string? Code, string Name, Guid CategoryId, decimal? EstNetWeightMin, decimal? EstNetWeightMax, decimal? MakingValue, decimal? WastagePercent, string? Notes)
{
    public DesignValues ToValues() => new(Name, CategoryId, EstNetWeightMin, EstNetWeightMax, MakingValue, WastagePercent, Notes);
}

public sealed record CreateDesign(DesignInput Design);

public sealed record UpdateDesign(Guid Id, DesignInput Design, uint RowVersion);

public sealed record SetDesignStatus(Guid Id, bool Active, uint RowVersion);

public sealed record DesignDto(
    Guid Id, string Code, string Name, Guid CategoryId, string? CategoryCode, string? CategoryName, decimal? EstNetWeightMin, decimal? EstNetWeightMax,
    decimal? MakingValue, decimal? WastagePercent, string? Notes, bool Active, uint RowVersion, string? MainCategoryName);

public sealed class ListDesignsValidator : AbstractValidator<ListDesigns>
{
    public const int MaxLimit = 1000;

    public ListDesignsValidator()
    {
        RuleFor(q => q.Limit).InclusiveBetween(1, MaxLimit).WithErrorCode("limit_invalid").WithMessage($"The limit is 1 to {MaxLimit}.");
        RuleFor(q => q.Search).MaximumLength(100).WithErrorCode("search_invalid").WithMessage("The search text has at most 100 characters.");
    }
}

/// <summary>The design catalogue (InventoryMasters.md §1.4).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class DesignService(
    CompanyGuard guard, IMasterRepository repository, IInventorySettings settings, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<DesignDto>> ListAsync(ListDesigns query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var categories = (await repository.ListCategoriesAsync(company.Id, cancellationToken)).ToDictionary(c => c.Id);
        var mainCategories = (await repository.ListMainCategoriesAsync(company.Id, cancellationToken)).ToDictionary(m => m.Id);
        return (await repository.ListDesignsAsync(company.Id, query.Search?.Trim(), query.ActiveOnly, query.Limit, cancellationToken))
            .Select(d => ToDto(d, categories.GetValueOrDefault(d.CategoryId), mainCategories))
            .ToList();
    }

    public Task<DesignDto> CreateAsync(CreateDesign command, CancellationToken cancellationToken) => MasterErrors.RunAsync("design", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Design;
        var category = await RequireJewelleryAsync(company.Id, input.CategoryId, cancellationToken);
        string code;
        if (string.IsNullOrWhiteSpace(input.Code))
        {
            var format = (await settings.GetAsync(company.Id, cancellationToken)).DesignFormat;
            code = CodeFormat.Render(format, await repository.NextDesignValueAsync(company.Id, cancellationToken), timeProvider.GetUtcNow());
        }
        else
        {
            code = MasterText.Code(input.Code);
            await EnsureUniqueAsync(company.Id, code, null, cancellationToken);
        }

        var design = Design.Create(company.Id, code, input.ToValues());
        CheckOverrides(design, category);
        repository.Add(design);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.design.created", $"Design {design.Code} created.", "Design", design.Id, null, Snapshot(design)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(design, category, cancellationToken);
    });

    public Task<DesignDto> UpdateAsync(UpdateDesign command, CancellationToken cancellationToken) => MasterErrors.RunAsync("design", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var design = await RequireAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, design, design.RowVersion, command.RowVersion, "design");
        var input = command.Design;
        var category = await RequireJewelleryAsync(company.Id, input.CategoryId, cancellationToken);
        var before = Snapshot(design);
        var code = string.IsNullOrWhiteSpace(input.Code) ? design.Code : MasterText.Code(input.Code);
        if (!string.Equals(code, design.Code, StringComparison.Ordinal))
        {
            await EnsureUniqueAsync(company.Id, code, design.Id, cancellationToken);
            design.Rename(code);
        }

        design.Apply(input.ToValues());
        CheckOverrides(design, category);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.design.updated", $"Design {design.Code} changed.", "Design", design.Id, before, Snapshot(design)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(design, category, cancellationToken);
    });

    public Task<DesignDto> SetStatusAsync(SetDesignStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("design", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var design = await RequireAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, design, design.RowVersion, command.RowVersion, "design");
        var category = command.Active
            ? await RequireJewelleryAsync(company.Id, design.CategoryId, cancellationToken)
            : await repository.GetCategoryAsync(company.Id, design.CategoryId, cancellationToken);
        var before = Snapshot(design);
        design.SetActive(command.Active);
        var action = command.Active ? "inventory.design.reactivated" : "inventory.design.deactivated";
        await audit.RecordAsync(InventoryAudit.Entry(action, $"Design {design.Code} {(command.Active ? "reactivated" : "deactivated")}.", "Design", design.Id, before, Snapshot(design)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(design, category, cancellationToken);
    });

    private static void CheckOverrides(Design design, ItemCategory category)
    {
        if (design.MakingValue is > 100 && category.MakingBasis == MakingBases.PercentOfMetal)
        {
            throw InventoryValidation.Invalid(InventoryErrors.PricingInvalid, "makingValue", "The category charges making as a percentage of the metal: at most 100.");
        }
    }

    private static IReadOnlyDictionary<string, object?> Snapshot(Design d) => new Dictionary<string, object?>
    {
        ["code"] = d.Code,
        ["name"] = d.Name,
        ["categoryId"] = d.CategoryId,
        ["estNetWeightMin"] = d.EstNetWeightMin is { } min ? InventoryFormat.Number(min) : null,
        ["estNetWeightMax"] = d.EstNetWeightMax is { } max ? InventoryFormat.Number(max) : null,
        ["makingValue"] = d.MakingValue is { } m ? InventoryFormat.Number(m) : null,
        ["wastagePercent"] = d.WastagePercent is { } w ? InventoryFormat.Number(w) : null,
        ["notes"] = d.Notes,
        ["active"] = d.Active,
    };

    private async Task<DesignDto> ToDtoAsync(Design design, ItemCategory? category, CancellationToken cancellationToken)
    {
        var main = category?.MainCategoryId is { } id ? await repository.GetMainCategoryAsync(design.OrganizationId, id, cancellationToken) : null;
        return ToDto(design, category, main is null ? [] : new Dictionary<Guid, MainCategory> { [main.Id] = main });
    }

    private static DesignDto ToDto(Design d, ItemCategory? category, Dictionary<Guid, MainCategory> mainCategories) => new(
        d.Id, d.Code, d.Name, d.CategoryId, category?.Code, category?.Name, d.EstNetWeightMin, d.EstNetWeightMax, d.MakingValue, d.WastagePercent, d.Notes, d.Active,
        d.RowVersion, category?.MainCategoryId is { } id ? mainCategories.GetValueOrDefault(id)?.Name : null);

    private async Task EnsureUniqueAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await repository.DesignCodeExistsAsync(organizationId, code, exceptId, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.CodeDuplicate, $"The design code {code} is already used.");
        }
    }

    private async Task<ItemCategory> RequireJewelleryAsync(Guid organizationId, Guid categoryId, CancellationToken cancellationToken)
    {
        var category = await repository.GetCategoryAsync(organizationId, categoryId, cancellationToken);
        return category is { Active: true, Kind: CategoryKinds.Jewellery }
            ? category
            : throw InventoryValidation.Invalid(InventoryErrors.CategoryInvalid, "categoryId", "Choose an active jewellery category.");
    }

    private async Task<Design> RequireAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetDesignAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Design", id);
}

public static class DesignHandler
{
    public static Task<IReadOnlyList<DesignDto>> Handle(ListDesigns query, DesignService service, CancellationToken cancellationToken) => service.ListAsync(query, cancellationToken);

    public static Task<DesignDto> Handle(CreateDesign command, DesignService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<DesignDto> Handle(UpdateDesign command, DesignService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<DesignDto> Handle(SetDesignStatus command, DesignService service, CancellationToken cancellationToken) => service.SetStatusAsync(command, cancellationToken);
}
