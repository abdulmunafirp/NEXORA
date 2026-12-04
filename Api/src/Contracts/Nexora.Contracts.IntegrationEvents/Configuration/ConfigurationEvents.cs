namespace Nexora.Contracts.IntegrationEvents.Configuration;

/// <summary>One business setting declared by a service (ConfigurationSettings.md §1.1).</summary>
/// <param name="Key">Setting key <c>{module}.{name}</c> (lower case, dots and hyphens).</param>
/// <param name="DataType"><c>String</c>, <c>Integer</c>, <c>Decimal</c>, <c>Boolean</c>, <c>Enum</c>, <c>NumberingFormat</c> or <c>Json</c>.</param>
/// <param name="DefaultValueJson">The default value, JSON-encoded (e.g. <c>"dd/MM/yyyy"</c>, <c>365</c>).</param>
/// <param name="ValidationJson">Rules as a JSON object (min/max, minLength/maxLength, regex, values, format, schema) or null.</param>
/// <param name="AllowGlobal">Can be set globally.</param>
/// <param name="AllowOrganization">Can be set per organisation.</param>
/// <param name="Description">Purpose shown to administrators.</param>
/// <param name="IsSensitive">Must be false: secrets are never stored in the Configuration service (rejected at registration).</param>
public sealed record SettingDeclaration(
    string Key,
    string DataType,
    string DefaultValueJson,
    string? ValidationJson,
    bool AllowGlobal,
    bool AllowOrganization,
    string Description,
    bool IsSensitive = false);

/// <summary>
/// Published by a service that declares settings, with its complete catalogue (ConfigurationSettings.md §1.1). The
/// Configuration service adds new definitions, marks missing ones of that service inactive (values kept), rejects
/// sensitive definitions and keys owned by another service, and ignores an unchanged hash (S5-Q4).
/// </summary>
public sealed record SettingCatalogRegisteredV1(
    string ServiceName,
    string CatalogHash,
    IReadOnlyList<SettingDeclaration> Definitions) : IntegrationEvent;

/// <summary>Published by the Configuration service when a setting value was set or removed (ConfigurationSettings.md §1.2).</summary>
/// <param name="Key">Changed setting.</param>
/// <param name="Scope"><c>Global</c> or <c>Organization</c>.</param>
/// <param name="TargetOrganizationId">Organisation of an <c>Organization</c> value; null for <c>Global</c>.</param>
public sealed record SettingChangedV1(string Key, string Scope, Guid? TargetOrganizationId) : IntegrationEvent;
