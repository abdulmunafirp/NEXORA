using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Workflow.Application;
using Nexora.Workflow.Application.Approvals;
using Wolverine;

namespace Nexora.Workflow.Api.Controllers;

/// <summary>Body of <c>PUT /rules/{id}</c>.</summary>
public sealed record UpdateRuleRequest(RuleRequest Rule, uint RowVersion);

/// <summary>Body of deactivate / reactivate.</summary>
public sealed record RuleStatusRequest(uint RowVersion);

/// <summary>Body of approve (optional comment) and reject (comment required).</summary>
public sealed record DecisionRequest(string? Comment, uint RowVersion);

/// <summary>Approval rules of the active company (ApprovalWorkflow.md §1.2). Changes are audited (category Configuration).</summary>
[Route("api/v1/workflow")]
public sealed class ApprovalRulesController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("rules")]
    [HasPermission(WorkflowPermissions.RuleView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ApprovalRuleDto>>>> List([FromQuery] string? transactionType, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ApprovalRuleDto>>(new ListApprovalRules(transactionType), cancellationToken));

    [HttpGet("rules/{id:guid}")]
    [HasPermission(WorkflowPermissions.RuleView)]
    public async Task<ActionResult<ApiResponse<ApprovalRuleDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalRuleDto>(new GetApprovalRule(id), cancellationToken));

    [HttpPost("rules")]
    [HasPermission(WorkflowPermissions.RuleConfigure)]
    public async Task<ActionResult<ApiResponse<ApprovalRuleDto>>> Create([FromBody] RuleRequest rule, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<ApprovalRuleDto>(new CreateApprovalRule(rule), cancellationToken);
        return CreatedResponse($"/api/v1/workflow/rules/{created.Id}", created);
    }

    [HttpPut("rules/{id:guid}")]
    [HasPermission(WorkflowPermissions.RuleConfigure)]
    public async Task<ActionResult<ApiResponse<ApprovalRuleDto>>> Update(Guid id, [FromBody] UpdateRuleRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalRuleDto>(new UpdateApprovalRule(id, request.Rule, request.RowVersion), cancellationToken));

    [HttpPost("rules/{id:guid}/deactivate")]
    [HasPermission(WorkflowPermissions.RuleConfigure)]
    public async Task<ActionResult<ApiResponse<ApprovalRuleDto>>> Deactivate(Guid id, [FromBody] RuleStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalRuleDto>(new SetApprovalRuleStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("rules/{id:guid}/reactivate")]
    [HasPermission(WorkflowPermissions.RuleConfigure)]
    public async Task<ActionResult<ApiResponse<ApprovalRuleDto>>> Reactivate(Guid id, [FromBody] RuleStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalRuleDto>(new SetApprovalRuleStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>Active roles for the level role picker (User Administration <c>ApproverCheck.ListRoles</c>).</summary>
    [HttpGet("roles")]
    [HasPermission(WorkflowPermissions.RuleView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ApproverRoleDto>>>> Roles(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ApproverRoleDto>>(new ListApproverRoles(), cancellationToken));

    /// <summary>All approvals of the company (administration / monitoring).</summary>
    [HttpGet("instances")]
    [HasPermission(WorkflowPermissions.RuleView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ApprovalInstanceDto>>>> Instances(
        [FromQuery] string? status,
        [FromQuery] string? transactionType,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<ApprovalInstanceDto>>(new SearchApprovalInstances(status, transactionType, pageNumber, Size(pageSize)), cancellationToken));

    private static int Size(int pageSize) => Math.Clamp(pageSize, PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
}

/// <summary>
/// Approvals of the caller (ApprovalWorkflow.md §1.3, §1.5). Eligibility follows the rule's role (checked fresh in User
/// Administration) or System Administrator, and segregation of duties; decisions are audited (category Transaction).
/// </summary>
[Route("api/v1/workflow/approvals")]
public sealed class ApprovalsController(IMessageBus bus, BulkApprovalCoordinator bulk) : ApiControllerBase
{
    /// <summary>
    /// Approves several approvals; each item is approved (or fails) on its own with the single-approval rules. The answer
    /// is 200 with one outcome per item, also when some failed.
    /// </summary>
    [HttpPost("bulk-approve")]
    [HasPermission(WorkflowPermissions.ApprovalDecide)]
    public async Task<ActionResult<ApiResponse<BulkApprovalResultDto>>> BulkApprove([FromBody] BulkApproveInstances request, CancellationToken cancellationToken) =>
        OkResponse(await bulk.RunAsync(request, cancellationToken));

    /// <summary>Pending approvals the caller may decide now.</summary>
    [HttpGet("mine")]
    [HasPermission(WorkflowPermissions.ApprovalView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ApprovalInstanceDto>>>> Mine(
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<ApprovalInstanceDto>>(new ListMyApprovals(Math.Max(pageNumber, 1), Size(pageSize)), cancellationToken));

    /// <summary>Approvals in which the caller decided a level.</summary>
    [HttpGet("history")]
    [HasPermission(WorkflowPermissions.ApprovalView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ApprovalInstanceDto>>>> History(
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<ApprovalInstanceDto>>(new ListMyDecisions(Math.Max(pageNumber, 1), Size(pageSize)), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(WorkflowPermissions.ApprovalView)]
    public async Task<ActionResult<ApiResponse<ApprovalInstanceDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalInstanceDto>(new GetApprovalInstance(id), cancellationToken));

    /// <summary>The approval trail of one transaction (e.g. a journal), every submission oldest first.</summary>
    [HttpGet("by-transaction/{type}/{id:guid}")]
    [HasPermission(WorkflowPermissions.ApprovalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ApprovalInstanceDto>>>> Trail(string type, Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ApprovalInstanceDto>>(new GetApprovalTrail(type, id), cancellationToken));

    [HttpPost("{id:guid}/approve")]
    [HasPermission(WorkflowPermissions.ApprovalDecide)]
    public async Task<ActionResult<ApiResponse<ApprovalInstanceDto>>> Approve(Guid id, [FromBody] DecisionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalInstanceDto>(new ApproveInstance(id, request.Comment, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reject")]
    [HasPermission(WorkflowPermissions.ApprovalDecide)]
    public async Task<ActionResult<ApiResponse<ApprovalInstanceDto>>> Reject(Guid id, [FromBody] DecisionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApprovalInstanceDto>(new RejectInstance(id, request.Comment, request.RowVersion), cancellationToken));

    private static int Size(int pageSize) => Math.Clamp(pageSize, PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
}
