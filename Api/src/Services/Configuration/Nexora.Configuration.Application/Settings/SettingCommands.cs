using System.Text.Json;
using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Configuration.Domain.Settings;
using Nexora.Contracts.IntegrationEvents.Configuration;
using Nexora.Contracts.IntegrationEvents.Organizations;

namespace Nexora.Configuration.Application.Settings;

/// <summary>Sets a value at global or organisation level (<c>PUT /api/v1/settings/{key}</c>, ConfigurationSettings.md §1.2 step 3).</summary>
/// <param name="Key">Setting key.</param>
/// <param name="Scope"><c>Global</c> or <c>Organization</c>.</param>
/// <param name="OrganizationId">For <c>Organization</c>: the caller's active organisation (default when null).</param>
/// <param name="Value">The JSON value, validated against the definition.</param>
/// <param name="RowVersion">Row version of the value being replaced; required when a value already exists at that level.</param>
public sealed record SetSettingValue(string Key, string Scope, Guid? OrganizationId, JsonElement Value, uint? RowVersion);

/// <summary>Removes an override; the next level applies again (<c>DELETE /api/v1/settings/{key}</c>, §1.2 step 4).</summary>
public sealed record RemoveSettingValue(string Key, string Scope, Guid? OrganizationId);

public sealed class SetSettingValueValidator : AbstractValidator<SetSettingValue>
{
    public SetSettingValueValidator()
    {
        RuleFor(c => c.Key).NotEmpty().MaximumLength(SettingDefinition.KeyMaxLength);
        RuleFor(c => c.Scope).Must(s => SettingScopes.Normalise(s) is not null).WithErrorCode("setting.scope_invalid").WithMessage("Scope must be Global or Organization.");
        RuleFor(c => c.Value).Must(v => v.ValueKind != JsonValueKind.Undefined).WithErrorCode("setting.value_required").WithMessage("A value is required.");
    }
}

public sealed class RemoveSettingValueValidator : AbstractValidator<RemoveSettingValue>
{
    public RemoveSettingValueValidator()
    {
        RuleFor(c => c.Key).NotEmpty().MaximumLength(SettingDefinition.KeyMaxLength);
        RuleFor(c => c.Scope).Must(s => SettingScopes.Normalise(s) is not null).WithErrorCode("setting.scope_invalid").WithMessage("Scope must be Global or Organization.");
    }
}

public static class SetSettingValueHandler
{
    public static async Task<EffectiveSettingDto> Handle(
        SetSettingValue command,
        ISettingRepository repository,
        SettingChangeRules rules,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ISettingsCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var (definition, scope, organizationId) = await rules.AuthorizeAsync(command.Key, command.Scope, command.OrganizationId, cancellationToken);
        if (SettingValueRules.Validate(definition.DataType, Rules(definition), command.Value) is { } failure)
        {
            throw SettingErrors.Invalid("setting.value_invalid", "value", $"Invalid value for {definition.Key}: {failure}.");
        }

        var existing = await repository.GetValueAsync(definition.Id, scope, organizationId, cancellationToken);
        var before = existing?.Value;
        if (existing is null)
        {
            repository.Add(SettingValue.Create(definition, scope, organizationId, command.Value));
        }
        else
        {
            repository.ExpectVersion(existing, command.RowVersion ?? throw new ConflictException("concurrency_conflict", "The value exists already; send its rowVersion to replace it."));
            existing.Change(command.Value);
        }

        var after = JsonSerializer.Serialize(command.Value);
        if (before != after)
        {
            await SettingChanges.CommitAsync(definition, scope, organizationId, before, after, "config.setting.changed", publisher, audit, unitOfWork, evictor, currentUser, cancellationToken);
        }

        return await SettingChanges.CurrentAsync(repository, definition, currentUser, cancellationToken);
    }

    private static JsonElement? Rules(SettingDefinition definition)
    {
        if (definition.Validation is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(definition.Validation);
        return document.RootElement.Clone();
    }
}

public static class RemoveSettingValueHandler
{
    public static async Task<EffectiveSettingDto> Handle(
        RemoveSettingValue command,
        ISettingRepository repository,
        SettingChangeRules rules,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ISettingsCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var (definition, scope, organizationId) = await rules.AuthorizeAsync(command.Key, command.Scope, command.OrganizationId, cancellationToken);
        var existing = await repository.GetValueAsync(definition.Id, scope, organizationId, cancellationToken)
            ?? throw new NotFoundException($"No {scope.ToLowerInvariant()} value is set for '{definition.Key}'.");
        repository.Remove(existing);
        await SettingChanges.CommitAsync(definition, scope, organizationId, existing.Value, null, "config.setting.reset", publisher, audit, unitOfWork, evictor, currentUser, cancellationToken);
        return await SettingChanges.CurrentAsync(repository, definition, currentUser, cancellationToken);
    }
}

/// <summary>
/// Checks shared by set and remove: the definition exists and is active (404), the caller holds
/// <c>config.setting.configure-global</c> (global) or <c>config.setting.configure</c> (organisation) — denials are
/// audited —, the scope is allowed for the setting (400), and an organisation value targets the caller's active
/// organisation, which must be an active financial entity (403 / 400).
/// </summary>
public sealed class SettingChangeRules(ISettingRepository repository, IPermissionGuard guard, IOrganizationDirectory organizations, ICurrentUser currentUser)
{
    public async Task<(SettingDefinition Definition, string Scope, Guid? OrganizationId)> AuthorizeAsync(string key, string scopeText, Guid? requestedOrganizationId, CancellationToken cancellationToken)
    {
        var definition = await repository.GetDefinitionAsync(key, cancellationToken);
        if (definition is not { Active: true })
        {
            throw new NotFoundException("Setting", key);
        }

        var scope = SettingScopes.Normalise(scopeText)!;
        await guard.EnsureAsync(scope == SettingScopes.Global ? ConfigurationPermissions.ConfigureGlobal : ConfigurationPermissions.Configure, cancellationToken);
        if (!definition.AllowsScope(scope))
        {
            throw SettingErrors.Invalid("setting.scope_not_allowed", "scope", $"'{definition.Key}' cannot be set at {scope.ToLowerInvariant()} level.");
        }

        if (scope == SettingScopes.Global)
        {
            return (definition, scope, null);
        }

        var organizationId = SettingResolution.ActiveOrganization(requestedOrganizationId, currentUser);
        if (await organizations.FindAsync(organizationId, cancellationToken) is not { IsFinancialEntity: true, Active: true })
        {
            throw SettingErrors.Invalid("setting.organization_invalid", "organizationId", "Organisation values can only be set for an active financial entity (company).");
        }

        return (definition, scope, organizationId);
    }
}

/// <summary>Event, audit, commit and cache eviction of a setting change (§1.2 step 5).</summary>
public static class SettingChanges
{
    public static async Task CommitAsync(
        SettingDefinition definition, string scope, Guid? organizationId, string? before, string? after, string action,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ISettingsCacheEvictor evictor, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new SettingChangedV1(definition.Key, scope, organizationId) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Configuration,
            Action = action,
            Summary = $"Setting {definition.Key} {(after is null ? "reset" : "changed")} at {scope.ToLowerInvariant()} level.",
            EntityType = "Setting",
            EntityId = definition.Key,
            PreviousValues = Snapshot(scope, organizationId, before),
            NewValues = Snapshot(scope, organizationId, after),
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (scope == SettingScopes.Global)
        {
            await evictor.EvictGlobalAsync(cancellationToken);
        }
        else
        {
            await evictor.EvictOrganizationAsync(organizationId!.Value, cancellationToken);
        }
    }

    /// <summary>The setting as the caller's organisation sees it after the change.</summary>
    public static async Task<EffectiveSettingDto> CurrentAsync(ISettingRepository repository, SettingDefinition definition, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var settings = await SettingResolution.ResolveAsync(repository, SettingResolution.ActiveOrganization(null, currentUser), cancellationToken);
        return settings.First(s => s.Key == definition.Key);
    }

    private static Dictionary<string, object?> Snapshot(string scope, Guid? organizationId, string? value) => new()
    {
        ["scope"] = scope,
        ["organizationId"] = organizationId,
        ["value"] = value is null ? null : JsonSerializer.Deserialize<JsonElement>(value),
    };
}

/// <summary>
/// Consumes <see cref="OrganizationStatusChangedV1"/> (ConfigurationSettings.md §1.3): values of an inactive
/// organisation are kept but not served. Idempotent (processed events); the organisation's cache layer is evicted.
/// </summary>
public sealed class OrganizationStatusChangedHandler(ISettingRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, ISettingsCacheEvictor evictor, TimeProvider timeProvider)
{
    public const string ConsumerName = "config.organization-status";

    public async Task Handle(OrganizationStatusChangedV1 changed, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var organization = await repository.GetOrganizationAsync(changed.UnitId, cancellationToken);
        if (organization is null)
        {
            organization = KnownOrganization.Create(changed.UnitId);
            repository.Add(organization);
        }

        organization.SetStatus(changed.Status == OrganizationStatusValues.Active, timeProvider.GetUtcNow());
        processedEvents.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictOrganizationAsync(changed.UnitId, cancellationToken);
    }
}
