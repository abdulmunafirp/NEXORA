using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Organizations;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>Creates an organisation unit under a parent (OrganizationManagement.md §1.2 step 1).</summary>
public sealed record CreateOrganizationUnit(
    Guid TypeId,
    Guid? ParentId,
    string Code,
    string Name,
    string? LegalName = null,
    string? RegistrationNumber = null,
    string? BaseCurrencyCode = null,
    IReadOnlyList<AddressInput>? Addresses = null);

/// <summary>Edits the details of a unit. Code, type and parent are immutable. <c>Addresses</c> = null keeps the addresses unchanged; a list (also empty) replaces them.</summary>
public sealed record UpdateOrganizationUnit(
    Guid Id,
    string Name,
    string? LegalName,
    string? RegistrationNumber,
    string? BaseCurrencyCode,
    IReadOnlyList<AddressInput>? Addresses,
    uint RowVersion);

/// <summary>Deactivates a unit (blocked while it has active children or active user assignments, Q9).</summary>
public sealed record DeactivateOrganizationUnit(Guid Id, uint RowVersion);

/// <summary>Reactivates a unit (its parent must be active).</summary>
public sealed record ReactivateOrganizationUnit(Guid Id, uint RowVersion);

public sealed class CreateOrganizationUnitValidator : AbstractValidator<CreateOrganizationUnit>
{
    public CreateOrganizationUnitValidator()
    {
        RuleFor(c => c.TypeId).NotEmpty();
        RuleFor(c => c.Code).NotEmpty()
            .Must(code => OrganizationRules.IsValidCode(OrganizationRules.NormaliseCode(code)))
            .WithErrorCode("organization.code_invalid")
            .WithMessage("Code must be letters, digits, '-' or '_' (max 50).");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(c => c.LegalName).MaximumLength(OrganizationRules.LegalNameMaxLength);
        RuleFor(c => c.RegistrationNumber).MaximumLength(OrganizationRules.RegistrationNumberMaxLength);
        RuleFor(c => c.BaseCurrencyCode).Length(3).When(c => !string.IsNullOrWhiteSpace(c.BaseCurrencyCode));
        RuleForEach(c => c.Addresses).NotNull().WithErrorCode("address.required").WithMessage("An address entry is empty.")
            .SetValidator(new AddressInputValidator());
        RuleFor(c => c.Addresses).Must(AddressListRules.HasUniqueTypes).WithErrorCode("address.type_duplicate").WithMessage("Each address type may be used only once.");
    }
}

public sealed class UpdateOrganizationUnitValidator : AbstractValidator<UpdateOrganizationUnit>
{
    public UpdateOrganizationUnitValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(c => c.LegalName).MaximumLength(OrganizationRules.LegalNameMaxLength);
        RuleFor(c => c.RegistrationNumber).MaximumLength(OrganizationRules.RegistrationNumberMaxLength);
        RuleFor(c => c.BaseCurrencyCode).Length(3).When(c => !string.IsNullOrWhiteSpace(c.BaseCurrencyCode));
        RuleForEach(c => c.Addresses).NotNull().WithErrorCode("address.required").WithMessage("An address entry is empty.")
            .SetValidator(new AddressInputValidator());
        RuleFor(c => c.Addresses).Must(AddressListRules.HasUniqueTypes).WithErrorCode("address.type_duplicate").WithMessage("Each address type may be used only once.");
    }
}

public sealed class DeactivateOrganizationUnitValidator : AbstractValidator<DeactivateOrganizationUnit>
{
    public DeactivateOrganizationUnitValidator() => RuleFor(c => c.Id).NotEmpty();
}

public sealed class ReactivateOrganizationUnitValidator : AbstractValidator<ReactivateOrganizationUnit>
{
    public ReactivateOrganizationUnitValidator() => RuleFor(c => c.Id).NotEmpty();
}

public static class CreateOrganizationUnitHandler
{
    public static async Task<OrganizationUnitDto> Handle(
        CreateOrganizationUnit command,
        IOrganizationRepository repository,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        DataScopeUnitEviction scopeEviction,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var type = await repository.GetTypeAsync(command.TypeId, cancellationToken);
        if (type is null)
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("organization.type_unknown", "typeId", "Unknown unit type.")]);
        }

        OrganizationUnit? parent = null;
        if (command.ParentId is { } parentId)
        {
            parent = await repository.GetUnitAsync(parentId, cancellationToken);
            if (parent is null)
            {
                RuleViolations.ThrowIfAny([RuleViolations.Violation("organization.parent_unknown", "parentId", "Unknown parent unit.")]);
            }
        }

        var violations = OrganizationRules.CheckPlacement(type!, parent, command.BaseCurrencyCode).ToList();
        violations.AddRange(await CurrencyViolationsAsync(repository, command.BaseCurrencyCode, cancellationToken));
        RuleViolations.ThrowIfAny(violations);

        var code = OrganizationRules.NormaliseCode(command.Code);
        if (await repository.UnitCodeExistsAsync(code, cancellationToken))
        {
            throw new ConflictException("organization.code_duplicate", $"An organisation unit with code '{code}' already exists.");
        }

        if (type!.IsRoot && await repository.ActiveRootUnitExistsAsync(null, cancellationToken))
        {
            throw new ConflictException("organization.root_exists", "An active root unit already exists; only one is allowed.");
        }

        var unit = OrganizationUnit.Create(
            type,
            parent,
            code,
            new OrganizationUnitDetails(command.Name, command.LegalName, command.RegistrationNumber, command.BaseCurrencyCode));
        await OrganizationAddresses.ApplyAsync(unit, command.Addresses ?? [], repository, cancellationToken);
        repository.AddUnit(unit);

        await publisher.PublishAsync(new OrganizationCreatedV1(unit.Id, unit.ParentId, type.Code, unit.Code, unit.Name, unit.BaseCurrencyCode, type.IsFinancialEntity)
        {
            UserId = currentUser.UserId,
            OrganizationId = currentUser.OrganizationId,
        });
        var (_, created) = AuditChanges.Diff(null, OrganizationSnapshots.Of(unit, type.Code));
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Organization,
                Action = "admin.organization.created",
                Summary = $"Organisation unit {unit.Code} ({type.Name}) created.",
                EntityType = "OrganizationUnit",
                EntityId = unit.Id.ToString(),
                NewValues = created,
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // A new unit below a scoped unit widens include-descendants scopes (DataAccessScopes.md §1.2).
        await scopeEviction.EvictForUnitAsync(unit.Path, cancellationToken);
        return (await repository.GetUnitDtoAsync(unit.Id, cancellationToken))!;
    }

    internal static async Task<IReadOnlyList<RuleViolation>> CurrencyViolationsAsync(
        IOrganizationRepository repository,
        string? currencyCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currencyCode)
            || await repository.IsActiveCurrencyAsync(currencyCode.Trim().ToUpperInvariant(), cancellationToken))
        {
            return [];
        }

        return [RuleViolations.Violation("organization.currency_unknown", "baseCurrencyCode", $"'{currencyCode}' is not an active ISO 4217 currency.")];
    }
}

public static class UpdateOrganizationUnitHandler
{
    public static async Task<OrganizationUnitDto> Handle(
        UpdateOrganizationUnit command,
        IOrganizationRepository repository,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var unit = await repository.GetUnitAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit", command.Id);
        var type = (await repository.GetTypeAsync(unit.TypeId, cancellationToken))!;
        repository.ExpectVersion(unit, command.RowVersion);

        var violations = OrganizationRules.CheckCurrency(type, command.BaseCurrencyCode).ToList();
        violations.AddRange(await CreateOrganizationUnitHandler.CurrencyViolationsAsync(repository, command.BaseCurrencyCode, cancellationToken));
        RuleViolations.ThrowIfAny(violations);

        var before = OrganizationSnapshots.Of(unit, type.Code);
        unit.Update(type, new OrganizationUnitDetails(command.Name, command.LegalName, command.RegistrationNumber, command.BaseCurrencyCode));
        if (command.Addresses is not null)
        {
            await OrganizationAddresses.ApplyAsync(unit, command.Addresses, repository, cancellationToken);
        }

        var (previous, current) = AuditChanges.Diff(before, OrganizationSnapshots.Of(unit, type.Code));
        if (current is { Count: > 0 })
        {
            // Address rows live in their own table: touch the unit so the row version is checked and the change stamped.
            repository.MarkChanged(unit);
            await publisher.PublishAsync(new OrganizationUpdatedV1(unit.Id, unit.Code, unit.Name, unit.BaseCurrencyCode, current.Keys.ToList())
            {
                UserId = currentUser.UserId,
                OrganizationId = currentUser.OrganizationId,
            });
            await audit.RecordAsync(
                new AuditEntry
                {
                    Category = AuditCategories.Organization,
                    Action = "admin.organization.updated",
                    Summary = $"Organisation unit {unit.Code} updated ({string.Join(", ", current.Keys)}).",
                    EntityType = "OrganizationUnit",
                    EntityId = unit.Id.ToString(),
                    PreviousValues = previous,
                    NewValues = current,
                },
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return (await repository.GetUnitDtoAsync(unit.Id, cancellationToken))!;
    }
}

public static class DeactivateOrganizationUnitHandler
{
    public static async Task<OrganizationUnitDto> Handle(
        DeactivateOrganizationUnit command,
        IOrganizationRepository repository,
        IOrganizationAssignmentCheck assignments,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        DataScopeUnitEviction scopeEviction,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var unit = await repository.GetUnitAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit", command.Id);
        repository.ExpectVersion(unit, command.RowVersion);
        if (!unit.Active)
        {
            throw new ConflictException("organization.already_inactive", $"Organisation unit {unit.Code} is already inactive.");
        }

        if (await repository.HasActiveChildrenAsync(unit.Id, cancellationToken))
        {
            throw new ConflictException("organization.has_active_children", $"Organisation unit {unit.Code} has active child units; deactivate them first.");
        }

        if (await assignments.HasActiveUserAssignmentsAsync(unit.Id, cancellationToken))
        {
            throw new ConflictException("organization.has_active_users", $"Active users are assigned to organisation unit {unit.Code}.");
        }

        unit.Deactivate();
        await OrganizationStatusChanges.PublishAsync(unit, "admin.organization.deactivated", true, publisher, audit, currentUser, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scopeEviction.EvictForUnitAsync(unit.Path, cancellationToken);
        return (await repository.GetUnitDtoAsync(unit.Id, cancellationToken))!;
    }
}

public static class ReactivateOrganizationUnitHandler
{
    public static async Task<OrganizationUnitDto> Handle(
        ReactivateOrganizationUnit command,
        IOrganizationRepository repository,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        DataScopeUnitEviction scopeEviction,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var unit = await repository.GetUnitAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Organisation unit", command.Id);
        repository.ExpectVersion(unit, command.RowVersion);
        if (unit.Active)
        {
            throw new ConflictException("organization.already_active", $"Organisation unit {unit.Code} is already active.");
        }

        if (unit.ParentId is { } parentId)
        {
            var parent = await repository.GetUnitAsync(parentId, cancellationToken);
            if (parent?.Active != true)
            {
                throw new ConflictException("organization.parent_inactive", "The parent unit is inactive; reactivate it first.");
            }
        }
        else if (await repository.ActiveRootUnitExistsAsync(unit.Id, cancellationToken))
        {
            throw new ConflictException("organization.root_exists", "An active root unit already exists; only one is allowed.");
        }

        unit.Reactivate();
        await OrganizationStatusChanges.PublishAsync(unit, "admin.organization.reactivated", false, publisher, audit, currentUser, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scopeEviction.EvictForUnitAsync(unit.Path, cancellationToken);
        return (await repository.GetUnitDtoAsync(unit.Id, cancellationToken))!;
    }
}

internal static class OrganizationStatusChanges
{
    public static async Task PublishAsync(
        OrganizationUnit unit,
        string action,
        bool previousActive,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new OrganizationStatusChangedV1(unit.Id, OrganizationStatusValues.From(unit.Active))
        {
            UserId = currentUser.UserId,
            OrganizationId = currentUser.OrganizationId,
        });
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Organization,
                Action = action,
                Summary = $"Organisation unit {unit.Code} is now {(unit.Active ? "active" : "inactive")}.",
                EntityType = "OrganizationUnit",
                EntityId = unit.Id.ToString(),
                PreviousValues = new Dictionary<string, object?> { ["active"] = previousActive },
                NewValues = new Dictionary<string, object?> { ["active"] = unit.Active },
            },
            cancellationToken);
    }
}
