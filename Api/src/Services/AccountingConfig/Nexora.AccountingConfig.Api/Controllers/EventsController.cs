using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Events;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Controllers;

/// <summary>Body of <c>PUT /events/mappings/{id}</c>.</summary>
public sealed record UpdateMappingRequest(MappingRuleInput Rule, uint RowVersion);

/// <summary>Body of mapping deactivate / reactivate.</summary>
public sealed record MappingStatusRequest(uint RowVersion);

/// <summary>Body of <c>POST /events/mapping-sets/{code}/apply</c>: the template version (latest when omitted).</summary>
public sealed record ApplyMappingSetRequest(int? Version);

/// <summary>
/// Accounting events (AccountingEventMapping.md §1.1–§1.3): the platform catalogue with the company's completeness, the
/// company's mapping rules and a simulation that writes nothing.
/// </summary>
[Route("api/v1/accounts/events")]
public sealed class EventsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("definitions")]
    [HasPermission(AccountingConfigPermissions.EventView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EventDefinitionDto>>>> Definitions(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<EventDefinitionDto>>(new ListEventDefinitions(), cancellationToken));

    /// <summary>Active posting accounts for fixed mapping targets.</summary>
    [HttpGet("form/accounts")]
    [HasPermission(AccountingConfigPermissions.EventView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MappingAccountOption>>>> FormAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MappingAccountOption>>(new ListMappingAccountOptions(), cancellationToken));

    [HttpGet("mappings")]
    [HasPermission(AccountingConfigPermissions.EventView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MappingRuleDto>>>> Mappings([FromQuery] string? eventCode, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MappingRuleDto>>(new ListEventMappings(eventCode), cancellationToken));

    [HttpPost("mappings")]
    [HasPermission(AccountingConfigPermissions.EventConfigure)]
    public async Task<ActionResult<ApiResponse<MappingRuleDto>>> Create([FromBody] MappingRuleInput rule, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<MappingRuleDto>(new CreateEventMapping(rule), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/events/mappings?eventCode={created.EventCode}", created);
    }

    [HttpPut("mappings/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.EventConfigure)]
    public async Task<ActionResult<ApiResponse<MappingRuleDto>>> Update(Guid id, [FromBody] UpdateMappingRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MappingRuleDto>(new UpdateEventMapping(id, request.Rule, request.RowVersion), cancellationToken));

    [HttpPost("mappings/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.EventConfigure)]
    public async Task<ActionResult<ApiResponse<MappingRuleDto>>> Deactivate(Guid id, [FromBody] MappingStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MappingRuleDto>(new SetEventMappingStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("mappings/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.EventConfigure)]
    public async Task<ActionResult<ApiResponse<MappingRuleDto>>> Reactivate(Guid id, [FromBody] MappingStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MappingRuleDto>(new SetEventMappingStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>The lines a sample payload would post, with the matched rules and problems; nothing is written.</summary>
    [HttpPost("simulate")]
    [HasPermission(AccountingConfigPermissions.EventSimulate)]
    public async Task<ActionResult<ApiResponse<ResolutionResult>>> Simulate([FromBody] SimulateEvent request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ResolutionResult>(request, cancellationToken));

    /// <summary>The seeded mapping sets, the company's chart standard and the sets applied to the company (OperationalAccountingEvents.md §2).</summary>
    [HttpGet("mapping-sets")]
    [HasPermission(AccountingConfigPermissions.EventView)]
    public async Task<ActionResult<ApiResponse<MappingSetsDto>>> ListSets(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MappingSetsDto>(new ListMappingSets(), cancellationToken));

    /// <summary>What applying a mapping set would create, use, add, keep or refuse; nothing is written (MS-R8).</summary>
    [HttpGet("mapping-sets/{code}/preview")]
    [HasPermission(AccountingConfigPermissions.EventView)]
    public async Task<ActionResult<ApiResponse<MappingSetPlanDto>>> PreviewSet(string code, [FromQuery] int? version, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MappingSetPlanDto>(new PreviewMappingSet(code, version), cancellationToken));

    /// <summary>Applies a mapping set atomically: missing accounts and company-wide rules; 409 on any conflict (MS-R4..R6).</summary>
    [HttpPost("mapping-sets/{code}/apply")]
    [HasPermission(AccountingConfigPermissions.EventApplyTemplate)]
    public async Task<ActionResult<ApiResponse<ApplyMappingSetResultDto>>> ApplySet(string code, [FromBody] ApplyMappingSetRequest? request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApplyMappingSetResultDto>(new ApplyMappingSet(code, request?.Version), cancellationToken));
}
