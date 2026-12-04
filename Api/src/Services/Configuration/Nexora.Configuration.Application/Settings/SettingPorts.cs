using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Nexora.Configuration.Domain.Settings;

namespace Nexora.Configuration.Application.Settings;

/// <summary>Persistence of the Configuration service.</summary>
public interface ISettingRepository
{
    Task<IReadOnlyList<SettingDefinition>> ListDefinitionsAsync(CancellationToken cancellationToken);

    Task<SettingDefinition?> GetDefinitionAsync(string key, CancellationToken cancellationToken);

    void Add(SettingDefinition definition);

    Task<SettingCatalogRegistration?> GetRegistrationAsync(string serviceName, CancellationToken cancellationToken);

    void Add(SettingCatalogRegistration registration);

    /// <summary>Values of one layer: global (<paramref name="organizationId"/> null) or one organisation.</summary>
    Task<IReadOnlyList<SettingValue>> ListValuesAsync(Guid? organizationId, CancellationToken cancellationToken);

    Task<SettingValue?> GetValueAsync(Guid definitionId, string scope, Guid? organizationId, CancellationToken cancellationToken);

    void Add(SettingValue value);

    void Remove(SettingValue value);

    Task<KnownOrganization?> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(KnownOrganization organization);

    /// <summary>Sets the row version the client last saw; saving fails with 409 when the row changed since.</summary>
    void ExpectVersion(SettingValue value, uint rowVersion);
}

/// <summary>Evicts the shared settings cache layers after a committed change (ConfigurationSettings.md §1.2 step 5).</summary>
public interface ISettingsCacheEvictor
{
    Task EvictGlobalAsync(CancellationToken cancellationToken);

    Task EvictOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Facts of an organisation unit from User Administration.</summary>
public sealed record OrganizationFacts(Guid Id, string Code, bool IsFinancialEntity, bool Active);

/// <summary>Reads organisations from User Administration (gRPC <c>OrganizationService</c>, caller's token).</summary>
public interface IOrganizationDirectory
{
    /// <returns>Null when the unit does not exist.</returns>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.AuthorizationUnavailableException">User Administration could not answer.</exception>
    Task<OrganizationFacts?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>One level of a setting (global or organisation value) with its row version for concurrency.</summary>
public sealed record SettingLevelDto(JsonElement Value, uint RowVersion, DateTimeOffset? ModifiedAt, string? ModifiedBy);

/// <summary>A setting with its definition, levels and effective value (<c>GET /api/v1/settings/effective</c>).</summary>
public sealed record EffectiveSettingDto(
    string Key,
    string Module,
    string DataType,
    string Description,
    JsonElement? Validation,
    bool AllowGlobal,
    bool AllowOrganization,
    JsonElement DefaultValue,
    SettingLevelDto? Global,
    SettingLevelDto? Organization,
    JsonElement EffectiveValue,
    string Source,
    string? Preview);

/// <summary>All active settings of an organisation.</summary>
public sealed record EffectiveSettingsDto(Guid OrganizationId, IReadOnlyList<EffectiveSettingDto> Settings);

/// <summary>A raw layer entry for <c>SettingsService.GetSettingLayer</c>.</summary>
public sealed record SettingLayerItem(string Key, string? ValueJson, string? DefaultJson, string DataType);

/// <summary>400 responses with a code per broken rule.</summary>
public static class SettingErrors
{
    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);
}
