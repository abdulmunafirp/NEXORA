using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>The whole navigation tree, including inactive items (configuration view).</summary>
public sealed record ListMenuItems;

public sealed record CreateMenuItem(Guid? ParentId, string Code, string Title, string? Icon, string? Route, string? PermissionKey, int SortOrder);

public sealed record UpdateMenuItem(Guid Id, Guid? ParentId, string Title, string? Icon, string? Route, string? PermissionKey, int SortOrder, uint RowVersion);

public sealed record SetMenuItemStatus(Guid Id, bool Active, uint RowVersion);

public sealed class CreateMenuItemValidator : AbstractValidator<CreateMenuItem>
{
    public CreateMenuItemValidator()
    {
        RuleFor(c => c.Code).Must(c => MenuItem.IsValidCode(MenuItem.NormaliseCode(c))).WithErrorCode("menu.code_invalid").WithMessage("Menu code must be 2-100 letters, digits, '.' or '-', starting with a letter.");
        MenuRules.Details(this, c => c.Title, c => c.Icon, c => c.Route, c => c.PermissionKey);
    }
}

public sealed class UpdateMenuItemValidator : AbstractValidator<UpdateMenuItem>
{
    public UpdateMenuItemValidator() => MenuRules.Details(this, c => c.Title, c => c.Icon, c => c.Route, c => c.PermissionKey);
}

public static class ListMenuItemsHandler
{
    public static async Task<IReadOnlyList<MenuNodeDto>> Handle(ListMenuItems query, IAuthorizationRepository repository, CancellationToken cancellationToken) =>
        MenuTree.All(await repository.ListMenuItemsAsync(cancellationToken));
}

public static class CreateMenuItemHandler
{
    public static async Task<IReadOnlyList<MenuNodeDto>> Handle(CreateMenuItem command, IAuthorizationRepository repository, IRouteRegistry routes, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var code = MenuItem.NormaliseCode(command.Code);
        if (await repository.MenuCodeExistsAsync(code, cancellationToken))
        {
            throw new ConflictException("menu.code_duplicate", $"A menu item with code '{code}' already exists.");
        }

        var details = new MenuItemDetails(command.Title, command.Icon, command.Route, command.PermissionKey, command.SortOrder);
        await MenuRules.CheckAsync(repository, routes, null, command.ParentId, details, cancellationToken);
        var item = MenuItem.Create(command.ParentId, code, details);
        repository.Add(item);
        await audit.RecordAsync(MenuRules.Audit("admin.menu.created", $"Menu item {item.Code} created.", item, null, MenuRules.Snapshot(item)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return MenuTree.All(await repository.ListMenuItemsAsync(cancellationToken));
    }
}

public static class UpdateMenuItemHandler
{
    public static async Task<IReadOnlyList<MenuNodeDto>> Handle(UpdateMenuItem command, IAuthorizationRepository repository, IRouteRegistry routes, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var item = await MenuRules.RequireAsync(repository, command.Id, command.RowVersion, cancellationToken);
        var details = new MenuItemDetails(command.Title, command.Icon, command.Route, command.PermissionKey, command.SortOrder);
        await MenuRules.CheckAsync(repository, routes, item.Id, command.ParentId, details, cancellationToken);
        var before = MenuRules.Snapshot(item);
        item.Update(command.ParentId, details);
        var (previous, current) = AuditChanges.Diff(before, MenuRules.Snapshot(item));
        if (current is { Count: > 0 })
        {
            await audit.RecordAsync(MenuRules.Audit("admin.menu.updated", $"Menu item {item.Code} updated.", item, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return MenuTree.All(await repository.ListMenuItemsAsync(cancellationToken));
    }
}

public static class SetMenuItemStatusHandler
{
    public static async Task<IReadOnlyList<MenuNodeDto>> Handle(SetMenuItemStatus command, IAuthorizationRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var item = await MenuRules.RequireAsync(repository, command.Id, command.RowVersion, cancellationToken);
        if (item.Active != command.Active)
        {
            if (command.Active) item.Reactivate(); else item.Deactivate();
            await audit.RecordAsync(MenuRules.Audit(command.Active ? "admin.menu.reactivated" : "admin.menu.deactivated", $"Menu item {item.Code} {(command.Active ? "reactivated" : "deactivated")}.", item, new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return MenuTree.All(await repository.ListMenuItemsAsync(cancellationToken));
    }
}

/// <summary>Rules of the menu configuration (RolePermissionManagement.md §1.2).</summary>
public static class MenuRules
{
    public static void Details<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, string>> title,
        System.Linq.Expressions.Expression<Func<T, string?>> icon,
        System.Linq.Expressions.Expression<Func<T, string?>> route,
        System.Linq.Expressions.Expression<Func<T, string?>> permissionKey)
    {
        validator.RuleFor(title).NotEmpty().MaximumLength(MenuItem.TitleMaxLength);
        validator.RuleFor(icon).MaximumLength(MenuItem.IconMaxLength);
        validator.RuleFor(route).MaximumLength(MenuItem.RouteMaxLength);
        validator.RuleFor(permissionKey).MaximumLength(Permission.KeyMaxLength);
    }

    public static async Task<MenuItem> RequireAsync(IAuthorizationRepository repository, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var item = await repository.GetMenuItemAsync(id, cancellationToken) ?? throw new NotFoundException("Menu item", id);
        if (item.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The record was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(item, rowVersion);
        return item;
    }

    /// <summary>Known route (frontend registry), known permission key, existing parent that is not the item or below it.</summary>
    public static async Task CheckAsync(IAuthorizationRepository repository, IRouteRegistry routes, Guid? itemId, Guid? parentId, MenuItemDetails details, CancellationToken cancellationToken)
    {
        var violations = new List<RuleViolation>();
        if (!string.IsNullOrWhiteSpace(details.Route) && !routes.Contains(details.Route.Trim()))
        {
            violations.Add(RuleViolations.Violation("menu.route_unknown", "route", $"'{details.Route}' is not a route of the application."));
        }

        if (!string.IsNullOrWhiteSpace(details.PermissionKey) && (await repository.ListPermissionsByKeysAsync([details.PermissionKey.Trim()], cancellationToken)).Count == 0)
        {
            violations.Add(RuleViolations.Violation("menu.permission_unknown", "permissionKey", $"'{details.PermissionKey}' is not a registered permission."));
        }

        if (parentId is { } parent && !await IsValidParentAsync(repository, itemId, parent, cancellationToken))
        {
            violations.Add(RuleViolations.Violation("menu.parent_invalid", "parentId", "The parent does not exist or is the item itself or one of its children."));
        }

        RuleViolations.ThrowIfAny(violations);
    }

    private static async Task<bool> IsValidParentAsync(IAuthorizationRepository repository, Guid? itemId, Guid parentId, CancellationToken cancellationToken)
    {
        var items = await repository.ListMenuItemsAsync(cancellationToken);
        for (var current = items.FirstOrDefault(i => i.Id == parentId); current is not null; current = items.FirstOrDefault(i => i.Id == current.ParentId))
        {
            if (current.Id == itemId)
            {
                return false;
            }

            if (current.ParentId is null)
            {
                return true;
            }
        }

        return false;
    }

    public static Dictionary<string, object?> Snapshot(MenuItem item) => new()
    {
        ["code"] = item.Code,
        ["parentId"] = item.ParentId,
        ["title"] = item.Title,
        ["icon"] = item.Icon,
        ["route"] = item.Route,
        ["permissionKey"] = item.PermissionKey,
        ["sortOrder"] = item.SortOrder,
        ["active"] = item.Active,
    };

    public static AuditEntry Audit(string action, string summary, MenuItem item, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.Configuration,
        Action = action,
        Summary = summary,
        EntityType = "MenuItem",
        EntityId = item.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };
}
