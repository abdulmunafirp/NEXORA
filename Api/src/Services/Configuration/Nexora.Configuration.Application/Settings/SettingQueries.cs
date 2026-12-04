using System.Text.Json;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Configuration.Domain.Settings;

namespace Nexora.Configuration.Application.Settings;

/// <summary>All active settings with their effective values for an organisation (default: the token's organisation).</summary>
public sealed record GetEffectiveSettings(Guid? OrganizationId);

/// <summary>Effective values of some keys (all when empty) for gRPC <c>GetSettings</c>.</summary>
public sealed record GetSettingValues(Guid OrganizationId, IReadOnlyList<string> Keys);

/// <summary>One cache layer for gRPC <c>GetSettingLayer</c>: global (null) or the organisation's own values.</summary>
public sealed record GetSettingLayer(Guid? OrganizationId);

public static class GetEffectiveSettingsHandler
{
    public static async Task<EffectiveSettingsDto> Handle(GetEffectiveSettings query, ISettingRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var organizationId = SettingResolution.ActiveOrganization(query.OrganizationId, currentUser);
        var settings = await SettingResolution.ResolveAsync(repository, organizationId, cancellationToken);
        return new EffectiveSettingsDto(organizationId, settings);
    }
}

/// <summary>
/// Display preferences of the active organisation for every signed-in user (no permission needed): the resolved
/// <c>general.date-format</c> and <c>general.time-zone</c> (organisation → global → default, next_step.md R5).
/// </summary>
public sealed record GetDisplayPreferences;

/// <summary>Resolved display settings; <c>DateFormat</c> uses .NET tokens (<c>dd/MM/yyyy</c>), <c>TimeZone</c> is an IANA id.</summary>
public sealed record DisplayPreferencesDto(Guid OrganizationId, string DateFormat, string TimeZone);

public static class GetDisplayPreferencesHandler
{
    public const string DateFormatKey = "general.date-format";
    public const string TimeZoneKey = "general.time-zone";
    public const string FallbackDateFormat = "dd/MM/yyyy";
    public const string FallbackTimeZone = "UTC";

    public static async Task<DisplayPreferencesDto> Handle(GetDisplayPreferences query, ISettingRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var organizationId = SettingResolution.ActiveOrganization(null, currentUser);
        var settings = await SettingResolution.ResolveAsync(repository, organizationId, cancellationToken);
        return new DisplayPreferencesDto(organizationId, TextOf(settings, DateFormatKey) ?? FallbackDateFormat, TextOf(settings, TimeZoneKey) ?? FallbackTimeZone);
    }

    private static string? TextOf(IReadOnlyList<EffectiveSettingDto> settings, string key)
    {
        var setting = settings.FirstOrDefault(s => s.Key == key);
        return setting is { EffectiveValue.ValueKind: JsonValueKind.String } ? setting.EffectiveValue.GetString() : null;
    }
}

/// <summary>
/// All active settings of the active organisation for an export (DT-3), up to <c>Export:MaxRows</c>; audited
/// (<c>config.settings.exported</c>).
/// </summary>
public sealed record ExportSettings(Guid? OrganizationId);

public static class ExportSettingsHandler
{
    public static async Task<ExportResult<EffectiveSettingDto>> Handle(
        ExportSettings query,
        ISettingRepository repository,
        ICurrentUser currentUser,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        var organizationId = SettingResolution.ActiveOrganization(query.OrganizationId, currentUser);
        var settings = await SettingResolution.ResolveAsync(repository, organizationId, cancellationToken);
        var result = ExportResult<EffectiveSettingDto>.FromList(settings, options.Value.MaxRows);
        var filters = new Dictionary<string, object?> { ["organizationId"] = organizationId };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Configuration, "config.settings.exported", "Setting", result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetSettingValuesHandler
{
    public static async Task<IReadOnlyList<EffectiveSettingDto>> Handle(GetSettingValues query, ISettingRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var organizationId = SettingResolution.ActiveOrganization(query.OrganizationId, currentUser);
        var settings = await SettingResolution.ResolveAsync(repository, organizationId, cancellationToken);
        return query.Keys.Count == 0 ? settings : settings.Where(s => query.Keys.Contains(s.Key, StringComparer.Ordinal)).ToList();
    }
}

public static class GetSettingLayerHandler
{
    public static async Task<IReadOnlyList<SettingLayerItem>> Handle(GetSettingLayer query, ISettingRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var definitions = (await repository.ListDefinitionsAsync(cancellationToken)).Where(d => d.Active).ToList();
        if (query.OrganizationId is null)
        {
            var global = (await repository.ListValuesAsync(null, cancellationToken)).ToDictionary(v => v.DefinitionId);
            return definitions
                .Select(d => new SettingLayerItem(d.Key, global.TryGetValue(d.Id, out var v) && d.AllowGlobal ? v.Value : null, d.DefaultValue, d.DataType))
                .ToList();
        }

        var organizationId = SettingResolution.ActiveOrganization(query.OrganizationId, currentUser);
        if (!await SettingResolution.IsServedAsync(repository, organizationId, cancellationToken))
        {
            return [];
        }

        var own = await repository.ListValuesAsync(organizationId, cancellationToken);
        return definitions
            .Where(d => d.AllowOrganization)
            .SelectMany(d => own.Where(v => v.DefinitionId == d.Id).Select(v => new SettingLayerItem(d.Key, v.Value, null, d.DataType)))
            .ToList();
    }
}

/// <summary>Effective value resolution (ConfigurationSettings.md §1.2 step 1): organisation → global → default.</summary>
public static class SettingResolution
{
    /// <summary>
    /// The organisation to read or change: the token's active organisation. Another organisation is refused (403); switch
    /// organisation to work on it (same rule as audit and data scopes, S5-Q1).
    /// </summary>
    public static Guid ActiveOrganization(Guid? requested, ICurrentUser currentUser)
    {
        if (currentUser.ClientId is not null && requested is { } serviceRequested)
        {
            return serviceRequested; // service client (P2B-Q17): permission checked by the gRPC method, no organisation of its own
        }

        var active = currentUser.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active organisation.");
        return requested is null || requested == active
            ? active
            : throw new ForbiddenAccessException("Settings can only be read or changed for your active organisation. Switch organisation first.");
    }

    /// <summary>Values of an organisation User Administration reported inactive are kept but not served (§1.3).</summary>
    public static async Task<bool> IsServedAsync(ISettingRepository repository, Guid organizationId, CancellationToken cancellationToken) =>
        await repository.GetOrganizationAsync(organizationId, cancellationToken) is not { Active: false };

    public static async Task<IReadOnlyList<EffectiveSettingDto>> ResolveAsync(ISettingRepository repository, Guid organizationId, CancellationToken cancellationToken)
    {
        var definitions = (await repository.ListDefinitionsAsync(cancellationToken)).Where(d => d.Active).OrderBy(d => d.Module, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal);
        var global = (await repository.ListValuesAsync(null, cancellationToken)).ToDictionary(v => v.DefinitionId);
        var own = await IsServedAsync(repository, organizationId, cancellationToken)
            ? (await repository.ListValuesAsync(organizationId, cancellationToken)).ToDictionary(v => v.DefinitionId)
            : [];
        return definitions.Select(d => Resolve(d, Pick(global, d, d.AllowGlobal), Pick(own, d, d.AllowOrganization))).ToList();
    }

    public static EffectiveSettingDto Resolve(SettingDefinition definition, SettingValue? global, SettingValue? organization)
    {
        var (effective, source) = organization is not null ? (organization.Value, SettingScopes.Organization)
            : global is not null ? (global.Value, SettingScopes.Global)
            : (definition.DefaultValue, SettingScopes.Default);
        var value = Parse(effective);
        var preview = definition.DataType == SettingDataTypes.NumberingFormat && value.ValueKind == JsonValueKind.String && NumberingFormat.Check(value.GetString()!) is null
            ? NumberingFormat.Preview(value.GetString()!)
            : null;
        return new EffectiveSettingDto(
            definition.Key, definition.Module, definition.DataType, definition.Description,
            definition.Validation is null ? null : Parse(definition.Validation),
            definition.AllowGlobal, definition.AllowOrganization, Parse(definition.DefaultValue),
            Level(global), Level(organization), value, source, preview);
    }

    private static SettingValue? Pick(Dictionary<Guid, SettingValue> values, SettingDefinition definition, bool allowed) =>
        allowed && values.TryGetValue(definition.Id, out var value) ? value : null;

    private static SettingLevelDto? Level(SettingValue? value) =>
        value is null ? null : new SettingLevelDto(Parse(value.Value), value.RowVersion, value.ModifiedAt ?? value.CreatedAt, value.ModifiedBy ?? value.CreatedBy);

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
