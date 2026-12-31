using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

/// <summary>
/// Maps the domain rules of the masters to the documented answers (InventoryMasters.md): input rules → 400, state rules
/// (basis, in use, duplicate karigar) → 409.
/// </summary>
public static class MasterErrors
{
    private static readonly HashSet<string> Conflicts =
    [
        InventoryErrors.BasisRequired, InventoryErrors.PurityInUse, InventoryErrors.MetalInUse, InventoryErrors.CategoryInUse, InventoryErrors.MainCategoryInUse,
        InventoryErrors.LocationInUse, InventoryErrors.LocationDuplicate, InventoryErrors.CodeDuplicate,
    ];

    public static Exception Translate(DomainException exception, string property)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Conflicts.Contains(exception.Code)
            ? new ConflictException(exception.Code, exception.Message)
            : InventoryValidation.From(exception, property);
    }

    /// <summary>Runs a use case and translates its domain rules.</summary>
    public static async Task<T> RunAsync<T>(string property, Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (ex.Code.StartsWith("inventory.", StringComparison.Ordinal))
        {
            throw Translate(ex, property);
        }
    }

    public static ConflictException Conflict(string code, string message) => new(code, message);

    /// <summary>Optimistic concurrency: the row version the client read must still be current.</summary>
    public static void ExpectVersion(Action<object, uint> expect, object entity, uint current, uint expected, string what)
    {
        ArgumentNullException.ThrowIfNull(expect);
        if (current != expected)
        {
            throw new ConflictException("concurrency_conflict", $"The {what} was changed by someone else. Reload it and try again.");
        }

        expect(entity, expected);
    }
}

/// <summary>Kinds used by the Accounting Configuration tax contract (<c>tax_service.proto</c>; protocol values, not data).</summary>
public static class TaxContractKinds
{
    public const string Hsn = "HSN";
    public const string Sac = "SAC";
    public const string Goods = "Goods";
    public const string Service = "Service";

    /// <summary>The classification kind a category kind needs: services a SAC code, everything else an HSN code.</summary>
    public static string ClassificationFor(string categoryKind) => categoryKind == CategoryKinds.Service ? Sac : Hsn;

    /// <summary>The tax-code kind a category kind needs.</summary>
    public static string TaxCodeKindFor(string categoryKind) => categoryKind == CategoryKinds.Service ? Service : Goods;
}

/// <summary>Supplier type of a job worker (Party contract value, <c>party_lookup.proto</c>).</summary>
public static class PartyContractValues
{
    public const string JobWorker = "JobWorker";
}

/// <summary>Values of <c>ItemCategoryChangedV1.Change</c>.</summary>
public static class CategoryChanges
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deactivated = "Deactivated";
    public const string Reactivated = "Reactivated";
}
