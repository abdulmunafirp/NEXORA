using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sample.Application;
using Nexora.Sample.Application.Harness;
using Wolverine;

namespace Nexora.Sample.Api.Controllers;

/// <summary>Body of the harness: the contract name, its JSON payload and an optional fixed event id.</summary>
public sealed record PublishAccountingEventRequest(string Contract, JsonElement Payload, Guid? EventId);

/// <summary>
/// Development-only test harness (AccountingEventMapping.md §1.7, P2B-Q13): publishes one accounting event contract
/// through the outbox. Answers 404 unless <c>Harness:Enabled</c> is true and the environment is Development; not routed
/// through the gateway. Never writes GL – the Engine posts the event like any other.
/// </summary>
[Route("api/v1/dev/accounting-events")]
public sealed class AccountingEventHarnessController(IMessageBus bus, IOptions<HarnessOptions> options, IWebHostEnvironment environment) : ApiControllerBase
{
    [HttpPost]
    [HasPermission(SamplePermissions.HarnessPublish)]
    public async Task<IActionResult> Publish([FromBody] PublishAccountingEventRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled || !environment.IsDevelopment())
        {
            return NotFound();
        }

        var published = await bus.InvokeAsync<PublishedAccountingEvent>(new PublishAccountingEvent(request.Contract, request.Payload, request.EventId), cancellationToken);
        return Ok(ApiResponse.Ok(published));
    }
}
