using FluentValidation;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Organizations;

namespace Nexora.Inventory.Application.Masters;

/// <summary>Owner types of the Document service that belong to Inventory: images of designs, item categories and main categories.</summary>
public static class MasterImageOwners
{
    public const string Design = "inventory.design";
    public const string Category = "inventory.category";

    public const string MainCategory = "inventory.main-category";

    public static bool IsKnown(string ownerType) => ownerType is Design or Category or MainCategory;
}

public static class MasterImageActions
{
    public const string View = "View";
    public const string Attach = "Attach";
    public const string Remove = "Remove";

    public static bool IsKnown(string action) => action is View or Attach or Remove;

    /// <summary>Images follow the masters: whoever may see a master sees its images, whoever maintains it changes them.</summary>
    public static string RequiredKey(string action) => action == View ? InventoryPermissions.MasterView : InventoryPermissions.MasterConfigure;
}

/// <summary>Which of the given designs / categories exist in the caller's company (InventoryMasters.md §1.9).</summary>
public sealed record FindImageOwners(string OwnerType, IReadOnlyList<Guid> Ids);

/// <summary>The company (null when the caller has none that keeps inventory) and the ids found in it.</summary>
public sealed record ImageOwnersFound(Guid? CompanyId, bool CompanyActive, IReadOnlyList<Guid> Ids);

public static class FindImageOwnersHandler
{
    public static async Task<ImageOwnersFound> Handle(FindImageOwners query, CompanyGuard guard, IMasterRepository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        InventoryOrganization company;
        try
        {
            company = await guard.RequireCompanyAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenAccessException or ValidationException)
        {
            return new ImageOwnersFound(null, false, []);
        }

        IEnumerable<Guid> ids = query.OwnerType switch
        {
            MasterImageOwners.Design => (await repository.DesignCodesAsync(company.Id, query.Ids, cancellationToken)).Keys,
            MasterImageOwners.Category => (await repository.ListCategoriesAsync(company.Id, cancellationToken)).Select(c => c.Id).Where(query.Ids.Contains),
            _ => (await repository.ListMainCategoriesAsync(company.Id, cancellationToken)).Select(c => c.Id).Where(query.Ids.Contains),
        };
        return new ImageOwnersFound(company.Id, company.Active, ids.ToList());
    }
}
