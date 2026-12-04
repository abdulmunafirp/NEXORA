using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sample.Application;
using Nexora.Sample.Application.SampleItems;
using Wolverine;

namespace Nexora.Sample.Api.Controllers;

/// <summary>Sample items: reference REST endpoints for the platform template.</summary>
[Route("api/v1/sample-items")]
public sealed class SampleItemsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Lists sample items, newest first.</summary>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Items per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">A page of sample items.</response>
    [HttpGet]
    [HasPermission(SamplePermissions.ViewItems)]
    [ProducesResponseType<ApiResponse<PagedResult<SampleItemDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<SampleItemDto>>>> List(
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var page = await bus.InvokeAsync<PagedResult<SampleItemDto>>(new ListSampleItems(pageNumber, pageSize), cancellationToken);
        return OkResponse(page);
    }

    /// <summary>Gets one sample item.</summary>
    /// <param name="id">Item identifier.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The sample item.</response>
    /// <response code="404">No item with this identifier exists.</response>
    [HttpGet("{id:guid}")]
    [HasPermission(SamplePermissions.ViewItems)]
    [ProducesResponseType<ApiResponse<SampleItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<SampleItemDto>>> Get(Guid id, CancellationToken cancellationToken)
    {
        var item = await bus.InvokeAsync<SampleItemDto>(new GetSampleItem(id), cancellationToken);
        return OkResponse(item);
    }

    /// <summary>Creates a sample item and publishes <c>SampleItemCreatedV1</c> through the outbox.</summary>
    /// <remarks>
    /// Sample request:
    ///
    ///     POST /api/v1/sample-items
    ///     { "name": "Outbox check", "description": "Verifies RabbitMQ delivery" }
    ///
    /// The returned status is <c>Created</c>; shortly after, the consumer marks the item <c>Acknowledged</c>.
    /// </remarks>
    /// <param name="command">Item to create.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="201">The item was created.</response>
    /// <response code="409">An item with the same name already exists.</response>
    [HttpPost]
    [HasPermission(SamplePermissions.CreateItems)]
    [ProducesResponseType<ApiResponse<SampleItemDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SampleItemDto>>> Create(
        [FromBody] CreateSampleItem command,
        CancellationToken cancellationToken)
    {
        var item = await bus.InvokeAsync<SampleItemDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/sample-items/{item.Id}", item);
    }
}
