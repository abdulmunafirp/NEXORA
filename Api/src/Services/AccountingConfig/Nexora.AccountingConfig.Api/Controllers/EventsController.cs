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
}
