using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Configuration.Application;
using Nexora.Configuration.Application.Settings;
using Wolverine;

namespace Nexora.Configuration.Api.Controllers;

/// <summary>Body of <c>PUT /api/v1/settings/{key}</c>.</summary>
/// <param name="Scope"><c>Global</c> or <c>Organization</c>.</param>
/// <param name="OrganizationId">For <c>Organization</c>: the active organisation (default when omitted).</param>
/// <param name="Value">The value as JSON (string, number, boolean, object or array).</param>
/// <param name="RowVersion">Row version of the existing value at that level (required to replace it).</param>
public sealed record SetSettingRequest(string Scope, Guid? OrganizationId, JsonElement Value, uint? RowVersion);

/// <summary>
/// Business settings (ConfigurationSettings.md §1.2). Reading needs <c>config.setting.view</c>; changing a value also
/// needs <c>config.setting.configure</c> (organisation level) or <c>config.setting.configure-global</c> (global level),
/// checked in the use case because the body decides the level. Every change is audited.
/// </summary>
[Route("api/v1/settings")]
public sealed class SettingsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Every active setting with its definition, global and organisation values, effective value and source.</summary>
    [HttpGet("effective")]
    [HasPermission(ConfigurationPermissions.View)]
    public async Task<ActionResult<ApiResponse<EffectiveSettingsDto>>> Effective([FromQuery] Guid? organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<EffectiveSettingsDto>(new GetEffectiveSettings(organizationId), cancellationToken));

    /// <summary>
    /// Date format and time zone of the active organisation, for every signed-in user (the frontend formats all dates
    /// with them). No permission beyond authentication: they are display preferences, not configuration.
    /// </summary>
    [HttpGet("display")]
    public async Task<ActionResult<ApiResponse<DisplayPreferencesDto>>> Display(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<DisplayPreferencesDto>(new GetDisplayPreferences(), cancellationToken));

    /// <summary>Every active setting of the active organisation for an export (CSV/PDF built by the client), up to <c>Export:MaxRows</c>. Audited.</summary>
    [HttpGet("export")]
    [HasPermission(ConfigurationPermissions.Export)]
    public async Task<ActionResult<ApiResponse<ExportResult<EffectiveSettingDto>>>> Export([FromQuery] Guid? organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<EffectiveSettingDto>>(new ExportSettings(organizationId), cancellationToken));

    /// <summary>Sets a value at global or organisation level; answers the setting's new effective state.</summary>
    [HttpPut("{key}")]
    [HasPermission(ConfigurationPermissions.View)]
    public async Task<ActionResult<ApiResponse<EffectiveSettingDto>>> Set(string key, [FromBody] SetSettingRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<EffectiveSettingDto>(new SetSettingValue(key, request.Scope, request.OrganizationId, request.Value, request.RowVersion), cancellationToken));

    /// <summary>Removes the value of one level (reset to inherited); answers the setting's new effective state.</summary>
    [HttpDelete("{key}")]
    [HasPermission(ConfigurationPermissions.View)]
    public async Task<ActionResult<ApiResponse<EffectiveSettingDto>>> Remove(string key, [FromQuery] string scope, [FromQuery] Guid? organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<EffectiveSettingDto>(new RemoveSettingValue(key, scope, organizationId), cancellationToken));
}
