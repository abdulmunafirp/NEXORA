using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>Adds a hierarchy level (OrganizationManagement.md §1.1). No allowed parents = root type (only one may exist).</summary>
public sealed record CreateOrganizationUnitType(
    string Code,
    string Name,
    bool IsFinancialEntity,
    int SortOrder,
    IReadOnlyList<Guid> AllowedParentTypeIds);

/// <summary>Renames a type, changes its order, financial flag (only while unused) and allowed parents.</summary>
public sealed record UpdateOrganizationUnitType(
    Guid Id,
    string Name,
    bool IsFinancialEntity,
    int SortOrder,
    IReadOnlyList<Guid> AllowedParentTypeIds,
    uint RowVersion);

/// <summary>Deactivates an unused type.</summary>
public sealed record DeactivateOrganizationUnitType(Guid Id, uint RowVersion);

/// <summary>Reactivates a type.</summary>
public sealed record ReactivateOrganizationUnitType(Guid Id, uint RowVersion);

public sealed class CreateOrganizationUnitTypeValidator : AbstractValidator<CreateOrganizationUnitType>
{
    public CreateOrganizationUnitTypeValidator()
    {
        RuleFor(c => c.Code).NotEmpty()
            .Must(code => OrganizationRules.IsValidCode(OrganizationRules.NormaliseCode(code)))
            .WithErrorCode("organization.type_code_invalid")
            .WithMessage("Code must be letters, digits, '-' or '_' (max 50).");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(c => c.AllowedParentTypeIds).NotNull();
    }
}

public sealed class UpdateOrganizationUnitTypeValidator : AbstractValidator<UpdateOrganizationUnitType>
{
    public UpdateOrganizationUnitTypeValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(c => c.AllowedParentTypeIds).NotNull();
    }
}

public static class CreateOrganizationUnitTypeHandler
{
    public static async Task<OrganizationUnitTypeDto> Handle(
        CreateOrganizationUnitType command,
        IOrganizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var code = OrganizationRules.NormaliseCode(command.Code);
        if (await repository.TypeCodeExistsAsync(code, cancellationToken))
        {
            throw new ConflictException("organization.type_code_duplicate", $"A unit type with code '{code}' already exists.");
        }

        var types = await repository.ListTypesAsync(cancellationToken);
        RuleViolations.ThrowIfAny(OrganizationUnitTypeRules.CheckParents(command.AllowedParentTypeIds, types, null));

        var type = OrganizationUnitType.Create(code, command.Name, command.IsFinancialEntity, command.SortOrder, command.AllowedParentTypeIds);
        repository.AddType(type);
        var (_, created) = AuditChanges.Diff(null, OrganizationSnapshots.Of(type));
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Organization,
                Action = "admin.organization-type.created",
                Summary = $"Organisation unit type {type.Code} created.",
                EntityType = "OrganizationUnitType",
                EntityId = type.Id.ToString(),
                NewValues = created,
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OrganizationUnitTypeDto.From(type);
    }
}

public static class UpdateOrganizationUnitTypeHandler
{
    public static async Task<OrganizationUnitTypeDto> Handle(
        UpdateOrganizationUnitType command,
        IOrganizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var type = await repository.GetTypeAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit type", command.Id);
        repository.ExpectVersion(type, command.RowVersion);

        var types = await repository.ListTypesAsync(cancellationToken);
        RuleViolations.ThrowIfAny(OrganizationUnitTypeRules.CheckParents(command.AllowedParentTypeIds, types, type));

        var inUse = await repository.IsTypeInUseAsync(type.Id, cancellationToken);
        if (inUse && type.IsFinancialEntity != command.IsFinancialEntity)
        {
            throw new ConflictException("organization.type_in_use", $"Unit type {type.Code} is in use; its financial-entity flag cannot change.");
        }

        foreach (var removed in type.AllowedParents.Select(p => p.ParentTypeId).Except(command.AllowedParentTypeIds).ToList())
        {
            if (await repository.IsParentTypeInUseAsync(type.Id, removed, cancellationToken))
            {
                throw new ConflictException("organization.type_parent_in_use", "Existing units use this parent type; it cannot be removed.");
            }
        }

        var before = OrganizationSnapshots.Of(type);
        type.Rename(command.Name, command.SortOrder);
        type.SetFinancialEntity(command.IsFinancialEntity);
        type.SetAllowedParents(command.AllowedParentTypeIds);
        var (previous, current) = AuditChanges.Diff(before, OrganizationSnapshots.Of(type));
        if (current is { Count: > 0 })
        {
            await audit.RecordAsync(
                new AuditEntry
                {
                    Category = AuditCategories.Organization,
                    Action = "admin.organization-type.updated",
                    Summary = $"Organisation unit type {type.Code} updated ({string.Join(", ", current.Keys)}).",
                    EntityType = "OrganizationUnitType",
                    EntityId = type.Id.ToString(),
                    PreviousValues = previous,
                    NewValues = current,
                },
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return OrganizationUnitTypeDto.From(type);
    }
}

public static class DeactivateOrganizationUnitTypeHandler
{
    public static async Task<OrganizationUnitTypeDto> Handle(
        DeactivateOrganizationUnitType command,
        IOrganizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var type = await repository.GetTypeAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit type", command.Id);
        repository.ExpectVersion(type, command.RowVersion);
        if (!type.Active)
        {
            throw new ConflictException("organization.type_already_inactive", $"Unit type {type.Code} is already inactive.");
        }

        if (await repository.IsTypeInUseAsync(type.Id, cancellationToken))
        {
            throw new ConflictException("organization.type_in_use", $"Unit type {type.Code} is used by organisation units and cannot be deactivated.");
        }

        type.Deactivate();
        await RecordStatusAsync(type, "admin.organization-type.deactivated", true, audit, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OrganizationUnitTypeDto.From(type);
    }

    internal static ValueTask RecordStatusAsync(OrganizationUnitType type, string action, bool previous, IAuditPublisher audit, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Organization,
                Action = action,
                Summary = $"Organisation unit type {type.Code} is now {(type.Active ? "active" : "inactive")}.",
                EntityType = "OrganizationUnitType",
                EntityId = type.Id.ToString(),
                PreviousValues = new Dictionary<string, object?> { ["active"] = previous },
                NewValues = new Dictionary<string, object?> { ["active"] = type.Active },
            },
            cancellationToken);
}

public static class ReactivateOrganizationUnitTypeHandler
{
    public static async Task<OrganizationUnitTypeDto> Handle(
        ReactivateOrganizationUnitType command,
        IOrganizationRepository repository,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var type = await repository.GetTypeAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit type", command.Id);
        repository.ExpectVersion(type, command.RowVersion);
        if (type.Active)
        {
            throw new ConflictException("organization.type_already_active", $"Unit type {type.Code} is already active.");
        }

        type.Reactivate();
        await DeactivateOrganizationUnitTypeHandler.RecordStatusAsync(type, "admin.organization-type.reactivated", false, audit, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OrganizationUnitTypeDto.From(type);
    }
}

/// <summary>Rules that need the full set of types (exactly one root; parents exist and are active).</summary>
internal static class OrganizationUnitTypeRules
{
    public static IReadOnlyList<RuleViolation> CheckParents(
        IReadOnlyList<Guid> parentTypeIds,
        IReadOnlyList<OrganizationUnitType> allTypes,
        OrganizationUnitType? current)
    {
        var violations = new List<RuleViolation>();
        var isRoot = current?.IsRoot ?? parentTypeIds.Count == 0;
        if (current is null && isRoot && allTypes.Any(t => t.IsRoot))
        {
            violations.Add(RuleViolations.Violation("organization.root_type_exists", "allowedParentTypeIds", "A root type already exists; a new type needs at least one allowed parent type."));
        }

        if (current is { IsRoot: true } && parentTypeIds.Count > 0)
        {
            violations.Add(RuleViolations.Violation("organization.root_type_has_no_parents", "allowedParentTypeIds", "The root type cannot have parent types."));
        }

        if (current is { IsRoot: false } && parentTypeIds.Count == 0)
        {
            violations.Add(RuleViolations.Violation("organization.type_parent_required", "allowedParentTypeIds", "A non-root type needs at least one allowed parent type."));
        }

        foreach (var parentId in parentTypeIds.Distinct())
        {
            var parent = allTypes.FirstOrDefault(t => t.Id == parentId);
            if (parent is null || !parent.Active || parentId == current?.Id)
            {
                violations.Add(RuleViolations.Violation("organization.parent_type_invalid", "allowedParentTypeIds", $"Parent type {parentId} does not exist, is inactive or is the type itself."));
            }
        }

        return violations;
    }
}
