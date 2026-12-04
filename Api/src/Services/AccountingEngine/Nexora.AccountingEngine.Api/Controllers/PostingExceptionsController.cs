using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.AutoPosting;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of bulk reprocess.</summary>
public sealed record ReprocessRequest(IReadOnlyList<Guid>? Ids);

/// <summary>Body of discard.</summary>
public sealed record DiscardExceptionRequest(string Reason, uint RowVersion);

/// <summary>
/// Posting exceptions (AccountingEventMapping.md §1.5): accounting events that could not be posted; reprocess after the
/// cause is fixed (exit X2) or discard with a reason. The reconciliation compares events, Auto journals and exceptions (§1.6).
/// </summary>
[Route("api/v1/accounts/posting-exceptions")]
public sealed class PostingExceptionsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.PostingExceptionView)]
    public async Task<ActionResult<ApiResponse<PagedResult<PostingExceptionDto>>>> Search(
        [FromQuery] string? status, [FromQuery] string? eventCode, [FromQuery] string? reason,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<PostingExceptionDto>>(new SearchPostingExceptions(status, eventCode, reason, pageNumber, pageSize), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.PostingExceptionView)]
    public async Task<ActionResult<ApiResponse<PostingExceptionDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PostingExceptionDto>(new GetPostingException(id), cancellationToken));

    [HttpPost("{id:guid}/reprocess")]
    [HasPermission(EnginePermissions.PostingExceptionReprocess)]
    public async Task<ActionResult<ApiResponse<ReprocessOutcome>>> Reprocess(Guid id, CancellationToken cancellationToken) =>
        OkResponse((await bus.InvokeAsync<IReadOnlyList<ReprocessOutcome>>(new ReprocessPostingExceptions([id]), cancellationToken))[0]);

    /// <summary>Bulk reprocess (max 100); the answer lists the outcome per item.</summary>
    [HttpPost("reprocess")]
    [HasPermission(EnginePermissions.PostingExceptionReprocess)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReprocessOutcome>>>> ReprocessMany([FromBody] ReprocessRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ReprocessOutcome>>(new ReprocessPostingExceptions(request.Ids ?? []), cancellationToken));

    [HttpPost("{id:guid}/discard")]
    [HasPermission(EnginePermissions.PostingExceptionDiscard)]
    public async Task<ActionResult<ApiResponse<PostingExceptionDto>>> Discard(Guid id, [FromBody] DiscardExceptionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PostingExceptionDto>(new DiscardPostingException(id, request.Reason ?? string.Empty, request.RowVersion), cancellationToken));
}

/// <summary>The reconciliation of accounting events, automatic journals and exceptions (AccountingEventMapping.md §1.6).</summary>
[Route("api/v1/accounts/posting-reconciliation")]
public sealed class PostingReconciliationController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.PostingReconciliationView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReconciliationFinding>>>> Get([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ReconciliationFinding>>(new GetPostingReconciliation(from, to), cancellationToken));
}
