using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Authorization;

/// <summary>
/// Node of the navigation and permission tree (RolePermissionManagement.md §1.2): a module or feature (no route) or a
/// screen (route), with the permission that controls its visibility. Visibility is a convenience; APIs check permissions.
/// </summary>
public sealed partial class MenuItem : AuditableAggregateRoot<Guid>
{
    public const int CodeMaxLength = 100;
    public const int TitleMaxLength = 200;
    public const int IconMaxLength = 100;
    public const int RouteMaxLength = 300;

    private MenuItem()
    {
    }

    public Guid? ParentId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string? Icon { get; private set; }

    public string? Route { get; private set; }

    public string? PermissionKey { get; private set; }

    public int SortOrder { get; private set; }

    public bool Active { get; private set; } = true;

    public uint RowVersion { get; private set; }

    /// <summary>Letters (A-Z, a-z), digits, '.', '-', starting with a letter (e.g. <c>administration.users</c>); stored as typed, unique ignoring case.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodePattern().IsMatch(code);

    /// <summary>A code as entered: surrounding spaces removed, letter case kept (same rule as role and unit codes).</summary>
    public static string NormaliseCode(string? code) => (code ?? string.Empty).Trim();

    public static MenuItem Create(Guid? parentId, string code, MenuItemDetails details)
    {
        code = NormaliseCode(code);
        if (!IsValidCode(code))
        {
            throw new DomainException("menu.code_invalid", "Menu code must be 2-100 letters, digits, '.' or '-', starting with a letter.");
        }

        var item = new MenuItem { Id = Guid.CreateVersion7(), Code = code };
        item.Update(parentId, details);
        return item;
    }

    public void Update(Guid? parentId, MenuItemDetails details)
    {
        var title = (details.Title ?? string.Empty).Trim();
        if (title.Length is 0 or > TitleMaxLength)
        {
            throw new DomainException("menu.title_invalid", $"Title is required (max {TitleMaxLength}).");
        }

        ParentId = parentId;
        Title = title;
        Icon = Clean(details.Icon);
        Route = Clean(details.Route);
        PermissionKey = Clean(details.PermissionKey);
        SortOrder = details.SortOrder;
    }

    public void Deactivate() => Active = false;

    public void Reactivate() => Active = true;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9.-]{1,99}$")]
    private static partial Regex CodePattern();
}

/// <summary>Editable fields of a menu item.</summary>
public sealed record MenuItemDetails(string Title, string? Icon, string? Route, string? PermissionKey, int SortOrder);
