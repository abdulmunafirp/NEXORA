using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Role in the role list.</summary>
public sealed record RoleSummaryDto(Guid Id, string Code, string Name, string? Description, bool IsSystem, bool GrantsAll, bool Active, int PermissionCount, int HolderCount, uint RowVersion);

/// <summary>Role with its granted permission keys (empty for <c>grants_all</c>, which holds every active permission).</summary>
public sealed record RoleDto(Guid Id, string Code, string Name, string? Description, bool IsSystem, bool GrantsAll, bool Active, IReadOnlyList<string> PermissionKeys, uint RowVersion);

/// <summary>Permission in the catalogue, with the menu path it controls (for grouping in the matrix).</summary>
public sealed record PermissionDto(Guid Id, string Key, string Module, string Resource, string Action, string Description, string OwnerService, bool Active, string? MenuPath);

public sealed record ListRoles;

public sealed record GetRole(Guid Id);

public sealed record ListPermissions;

public sealed record CreateRole(string Code, string Name, string? Description);

public sealed record UpdateRole(Guid Id, string Name, string? Description, uint RowVersion);

public sealed record CopyRole(Guid SourceId, string Code, string Name);

public sealed record SetRoleStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ReplaceRolePermissions(Guid Id, IReadOnlyList<string> PermissionKeys, uint RowVersion);

public sealed class CreateRoleValidator : AbstractValidator<CreateRole>
{
    public CreateRoleValidator()
    {
        RuleFor(c => c.Code).Must(c => Role.IsValidCode(Role.NormaliseCode(c))).WithErrorCode("role.code_invalid").WithMessage("Role code must be 2-50 letters, digits, '-' or '_', starting with a letter.");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
    }
}

public sealed class UpdateRoleValidator : AbstractValidator<UpdateRole>
{
    public UpdateRoleValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(Role.NameMaxLength);
        RuleFor(c => c.Description).MaximumLength(Role.DescriptionMaxLength);
    }
}

public sealed class CopyRoleValidator : AbstractValidator<CopyRole>
{
    public CopyRoleValidator()
    {
        RuleFor(c => c.Code).Must(c => Role.IsValidCode(Role.NormaliseCode(c))).WithErrorCode("role.code_invalid").WithMessage("Role code must be 2-50 letters, digits, '-' or '_', starting with a letter.");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(Role.NameMaxLength);
    }
}

public static class ListRolesHandler
{
    public static async Task<IReadOnlyList<RoleSummaryDto>> Handle(ListRoles query, IAuthorizationRepository repository, CancellationToken cancellationToken)
    {
        var result = new List<RoleSummaryDto>();
        foreach (var role in await repository.ListRolesAsync(cancellationToken))
        {
            var holders = await repository.ListRoleHoldersAsync(role.Id, cancellationToken);
            result.Add(new RoleSummaryDto(role.Id, role.Code, role.Name, role.Description, role.IsSystem, role.GrantsAll, role.Active, role.Permissions.Count, holders.Select(h => h.UserId).Distinct().Count(), role.RowVersion));
        }

        return result.OrderByDescending(r => r.IsSystem).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>All roles for an export (DT-3), up to <c>Export:MaxRows</c>; audited (<c>admin.role.exported</c>).</summary>
public sealed record ExportRoles;

public static class ExportRolesHandler
{
    public static async Task<ExportResult<RoleSummaryDto>> Handle(
        ExportRoles query,
        IAuthorizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        var roles = await ListRolesHandler.Handle(new ListRoles(), repository, cancellationToken);
        var result = ExportResult<RoleSummaryDto>.FromList(roles, options.Value.MaxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.UserAdministration, "admin.role.exported", "Role", result, new Dictionary<string, object?>()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetRoleHandler
{
    public static async Task<RoleDto> Handle(GetRole query, IAuthorizationRepository repository, CancellationToken cancellationToken) =>
        await RoleMapping.ToDtoAsync(await RoleMapping.RequireAsync(repository, query.Id, cancellationToken), repository, cancellationToken);
}

public static class ListPermissionsHandler
{
    public static async Task<IReadOnlyList<PermissionDto>> Handle(ListPermissions query, IAuthorizationRepository repository, CancellationToken cancellationToken)
    {
        var menu = await repository.ListMenuItemsAsync(cancellationToken);
        string? PathOf(string key) => menu.FirstOrDefault(m => m.PermissionKey == key) is { } item ? MenuPath(menu, item) : null;
        return (await repository.ListPermissionsAsync(cancellationToken))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new PermissionDto(p.Id, p.Key, p.Module, p.Resource, p.Action, p.Description, p.OwnerService, p.Active, PathOf(p.Key)))
            .ToList();
    }

    private static string MenuPath(IReadOnlyList<MenuItem> menu, MenuItem item)
    {
        var titles = new List<string> { item.Title };
        for (var parent = menu.FirstOrDefault(m => m.Id == item.ParentId); parent is not null; parent = menu.FirstOrDefault(m => m.Id == parent.ParentId))
        {
            titles.Insert(0, parent.Title);
        }

        return string.Join(" › ", titles);
    }
}

public static class CreateRoleHandler
{
    public static async Task<RoleDto> Handle(CreateRole command, IAuthorizationRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var role = Role.Create(command.Code, command.Name, command.Description);
        await RoleMapping.EnsureUniqueAsync(repository, role.Code, role.Name, null, cancellationToken);
        repository.Add(role);
        await audit.RecordAsync(RoleMapping.Audit("admin.role.created", $"Role {role.Code} created.", role, null, RoleMapping.Snapshot(role, [])), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
    }
}

public static class UpdateRoleHandler
{
    public static async Task<RoleDto> Handle(UpdateRole command, IAuthorizationRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var role = await RoleMapping.RequireEditableAsync(repository, command.Id, command.RowVersion, cancellationToken);
        await RoleMapping.EnsureUniqueAsync(repository, null, command.Name.Trim(), role.Id, cancellationToken);
        var before = RoleMapping.Snapshot(role, []);
        role.Rename(command.Name, command.Description);
        var (previous, current) = AuditChanges.Diff(before, RoleMapping.Snapshot(role, []));
        if (current is { Count: > 0 })
        {
            await audit.RecordAsync(RoleMapping.Audit("admin.role.updated", $"Role {role.Code} updated.", role, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
    }
}

public static class CopyRoleHandler
{
    public static async Task<RoleDto> Handle(CopyRole command, IAuthorizationRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var source = await RoleMapping.RequireAsync(repository, command.SourceId, cancellationToken);
        if (source.GrantsAll)
        {
            throw new ConflictException("role.system_protected", "The System Administrator role cannot be copied; create a role and grant the permissions it needs.");
        }

        var role = Role.Create(command.Code, command.Name, source.Description);
        await RoleMapping.EnsureUniqueAsync(repository, role.Code, role.Name, null, cancellationToken);
        role.ReplacePermissions(source.Permissions.Select(p => p.PermissionId).ToList(), timeProvider.GetUtcNow(), currentUser.UserId);
        repository.Add(role);
        var keys = await RoleMapping.KeysAsync(role, repository, cancellationToken);
        await audit.RecordAsync(RoleMapping.Audit("admin.role.copied", $"Role {role.Code} created as a copy of {source.Code}.", role, null, RoleMapping.Snapshot(role, keys)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
    }
}
