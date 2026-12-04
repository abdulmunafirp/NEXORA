using System.Text.Json;
using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.Configuration.Domain.Settings;

/// <summary>Value types of settings (ConfigurationSettings.md §1.1).</summary>
public static class SettingDataTypes
{
    public const string String = "String";
    public const string Integer = "Integer";
    public const string Decimal = "Decimal";
    public const string Boolean = "Boolean";
    public const string Enum = "Enum";
    public const string NumberingFormat = "NumberingFormat";
    public const string Json = "Json";

    public static IReadOnlyList<string> All { get; } = [String, Integer, Decimal, Boolean, Enum, NumberingFormat, Json];
}

/// <summary>Where a value is set (ConfigurationSettings.md §1.2).</summary>
public static class SettingScopes
{
    public const string Global = "Global";
    public const string Organization = "Organization";

    /// <summary>Source of an effective value that comes from the definition.</summary>
    public const string Default = "Default";

    /// <summary>The canonical spelling of a scope (case-insensitive), or null when unknown.</summary>
    public static string? Normalise(string? scope) =>
        new[] { Global, Organization }.FirstOrDefault(s => string.Equals(s, scope?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// A business setting declared in code by its owning service and registered at startup (ConfigurationSettings.md §1.1).
/// Key format <c>{module}.{name}</c>; missing from the owner's latest catalogue → inactive (values kept).
/// </summary>
public sealed partial class SettingDefinition : AuditableAggregateRoot<Guid>
{
    public const int KeyMaxLength = 150;
    public const int ModuleMaxLength = 50;
    public const int ServiceMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    private SettingDefinition()
    {
    }

    public string Key { get; private set; } = string.Empty;

    public string Module { get; private set; } = string.Empty;

    public string OwnerService { get; private set; } = string.Empty;

    public string DataType { get; private set; } = string.Empty;

    /// <summary>Rules as a JSON object, or null.</summary>
    public string? Validation { get; private set; }

    /// <summary>The default, JSON-encoded.</summary>
    public string DefaultValue { get; private set; } = "null";

    public bool AllowGlobal { get; private set; }

    public bool AllowOrganization { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public bool Active { get; private set; } = true;

    public uint RowVersion { get; private set; }

    /// <summary>Lower-case <c>{module}.{name}</c>: letters, digits, dots and hyphens.</summary>
    public static bool IsValidKey(string? key) => key is { Length: > 0 and <= KeyMaxLength } && KeyPattern().IsMatch(key);

    /// <summary>
    /// Builds a definition after checking key, type, scopes, rules and default (the default must satisfy the rules).
    /// Returns the reason when it is invalid.
    /// </summary>
    public static (SettingDefinition? Definition, string? Error) TryDeclare(SettingDeclarationData data, string ownerService)
    {
        var error = Check(data);
        if (error is not null)
        {
            return (null, error);
        }

        var definition = new SettingDefinition { Id = Guid.CreateVersion7(), Key = data.Key, Module = data.Key[..data.Key.IndexOf('.', StringComparison.Ordinal)], OwnerService = ownerService };
        definition.Apply(data);
        return (definition, null);
    }

    /// <summary>Updates type, rules, default, scopes and description from the owner's catalogue and reactivates it.</summary>
    public string? Refresh(SettingDeclarationData data)
    {
        var error = Check(data);
        if (error is null)
        {
            Apply(data);
        }

        return error;
    }

    /// <summary>The definition is no longer in its owner's catalogue; values are kept but not served.</summary>
    public void Retire() => Active = false;

    public bool AllowsScope(string scope) => scope == SettingScopes.Global ? AllowGlobal : AllowOrganization;

    private void Apply(SettingDeclarationData data)
    {
        DataType = data.DataType;
        Validation = Normalise(data.ValidationJson);
        DefaultValue = Normalise(data.DefaultValueJson)!;
        AllowGlobal = data.AllowGlobal;
        AllowOrganization = data.AllowOrganization;
        Description = data.Description.Trim().Length <= DescriptionMaxLength ? data.Description.Trim() : data.Description.Trim()[..DescriptionMaxLength];
        Active = true;
    }

    private static string? Check(SettingDeclarationData data)
    {
        if (data.IsSensitive)
        {
            return "sensitive settings are not allowed (secrets never go into the Configuration service)";
        }

        if (!IsValidKey(data.Key))
        {
            return "the key must be {module}.{name} in lower case (letters, digits, dots, hyphens)";
        }

        if (!SettingDataTypes.All.Contains(data.DataType))
        {
            return $"unknown data type '{data.DataType}'";
        }

        if (!data.AllowGlobal && !data.AllowOrganization)
        {
            return "at least one scope (global or organisation) must be allowed";
        }

        if (string.IsNullOrWhiteSpace(data.Description))
        {
            return "a description is required";
        }

        return CheckRulesAndDefault(data);
    }

    private static string? CheckRulesAndDefault(SettingDeclarationData data)
    {
        try
        {
            using var rules = string.IsNullOrWhiteSpace(data.ValidationJson) ? null : JsonDocument.Parse(data.ValidationJson);
            if (rules is not null && rules.RootElement.ValueKind != JsonValueKind.Object)
            {
                return "validation rules must be a JSON object";
            }

            using var value = JsonDocument.Parse(data.DefaultValueJson);
            var failure = SettingValueRules.Validate(data.DataType, rules?.RootElement, value.RootElement);
            return failure is null ? null : $"the default value is invalid: {failure}";
        }
        catch (JsonException)
        {
            return "the default value and the rules must be valid JSON";
        }
    }

    private static string? Normalise(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(document.RootElement);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z0-9][a-z0-9-]*)+$")]
    private static partial Regex KeyPattern();
}

/// <summary>A declaration as received from a catalogue.</summary>
public sealed record SettingDeclarationData(
    string Key,
    string DataType,
    string DefaultValueJson,
    string? ValidationJson,
    bool AllowGlobal,
    bool AllowOrganization,
    string Description,
    bool IsSensitive);
