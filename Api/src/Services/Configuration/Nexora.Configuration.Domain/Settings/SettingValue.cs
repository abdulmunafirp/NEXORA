using System.Text.Json;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.Configuration.Domain.Settings;

/// <summary>A value of one definition at global scope or for one organisation (ConfigurationSettings.md §1.2).</summary>
public sealed class SettingValue : AuditableAggregateRoot<Guid>
{
    private SettingValue()
    {
    }

    public Guid DefinitionId { get; private set; }

    /// <summary><c>Global</c> or <c>Organization</c>.</summary>
    public string Scope { get; private set; } = SettingScopes.Global;

    /// <summary>The organisation of an <c>Organization</c> value; null for <c>Global</c>.</summary>
    public Guid? OrganizationId { get; private set; }

    /// <summary>JSON-encoded value.</summary>
    public string Value { get; private set; } = "null";

    public uint RowVersion { get; private set; }

    /// <summary>Creates a value; the caller has validated it against the definition.</summary>
    public static SettingValue Create(SettingDefinition definition, string scope, Guid? organizationId, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new SettingValue
        {
            Id = Guid.CreateVersion7(),
            DefinitionId = definition.Id,
            Scope = scope,
            OrganizationId = scope == SettingScopes.Organization ? organizationId : null,
            Value = JsonSerializer.Serialize(value),
        };
    }

    public void Change(JsonElement value) => Value = JsonSerializer.Serialize(value);
}

/// <summary>A service's last applied setting catalogue (hash comparison, S5-Q4).</summary>
public sealed class SettingCatalogRegistration
{
    private SettingCatalogRegistration()
    {
    }

    public string ServiceName { get; private set; } = string.Empty;

    public string CatalogHash { get; private set; } = string.Empty;

    public int DefinitionCount { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public static SettingCatalogRegistration Create(string serviceName) => new() { ServiceName = serviceName };

    public void Record(string catalogHash, int definitionCount, DateTimeOffset at)
    {
        CatalogHash = catalogHash;
        DefinitionCount = definitionCount;
        RegisteredAt = at;
    }
}

/// <summary>
/// Organisation status as announced by User Administration (<c>OrganizationStatusChangedV1</c>): values of an inactive
/// organisation are kept but not served (ConfigurationSettings.md §1.3).
/// </summary>
public sealed class KnownOrganization
{
    private KnownOrganization()
    {
    }

    public Guid OrganizationId { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public static KnownOrganization Create(Guid organizationId) => new() { OrganizationId = organizationId, Active = true };

    public void SetStatus(bool isActive, DateTimeOffset at)
    {
        Active = isActive;
        ChangedAt = at;
    }
}
