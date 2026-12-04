using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Controllers;

/// <summary>Body of <c>PUT /groups/{id}</c>.</summary>
public sealed record UpdateAccountGroupRequest(string Code, string Name, int SortOrder, uint RowVersion);

/// <summary>Body of <c>PUT /accounts/{id}</c>: the account attributes and the row version last read.</summary>
public sealed record UpdateLedgerAccountRequest(LedgerAccountInput Account, uint RowVersion);

/// <summary>Body of deactivate / reactivate.</summary>
public sealed record StatusChangeRequest(uint RowVersion);

/// <summary>Body of <c>POST /apply-template</c>.</summary>
public sealed record ApplyTemplateRequest(string TemplateCode);

/// <summary>Body of <c>POST /start-manual</c> and <c>PUT /profile</c>.</summary>
public sealed record AccountingStandardRequest(string? AccountingStandard);

/// <summary>
/// Chart of Accounts of the active company (ChartOfAccounts.md §1.6). Changes need an active company (financial entity);
/// every change is audited (category MasterData) and published.
/// </summary>
[Route("api/v1/accounts/chart")]
public sealed class ChartController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("types")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AccountTypeDto>>>> Types(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<AccountTypeDto>>(new ListAccountTypes(), cancellationToken));

    [HttpGet("classifications")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StatementClassificationDto>>>> Classifications(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<StatementClassificationDto>>(new ListStatementClassifications(), cancellationToken));

    /// <summary>The five types with their groups and accounts, nested.</summary>
    [HttpGet("tree")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<ChartTreeDto>>> Tree([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ChartTreeDto>(new GetChartTree(includeInactive), cancellationToken));

    [HttpGet("groups")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AccountGroupDto>>>> Groups([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<AccountGroupDto>>(new ListAccountGroups(includeInactive), cancellationToken));

    [HttpGet("groups/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<AccountGroupDto>>> Group(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AccountGroupDto>(new GetAccountGroup(id), cancellationToken));

    [HttpPost("groups")]
    [HasPermission(AccountingConfigPermissions.CoaCreate)]
    public async Task<ActionResult<ApiResponse<AccountGroupDto>>> CreateGroup([FromBody] CreateAccountGroup command, CancellationToken cancellationToken)
    {
        var group = await bus.InvokeAsync<AccountGroupDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/accounts/chart/groups/{group.Id}", group);
    }

    [HttpPut("groups/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.CoaEdit)]
    public async Task<ActionResult<ApiResponse<AccountGroupDto>>> UpdateGroup(Guid id, [FromBody] UpdateAccountGroupRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AccountGroupDto>(new UpdateAccountGroup(id, request.Code, request.Name, request.SortOrder, request.RowVersion), cancellationToken));

    [HttpPost("groups/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.CoaDeactivate)]
    public async Task<ActionResult<ApiResponse<AccountGroupDto>>> DeactivateGroup(Guid id, [FromBody] StatusChangeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AccountGroupDto>(new SetAccountGroupStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("groups/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.CoaDeactivate)]
    public async Task<ActionResult<ApiResponse<AccountGroupDto>>> ReactivateGroup(Guid id, [FromBody] StatusChangeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AccountGroupDto>(new SetAccountGroupStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>Paged ledger accounts with filters (type, group subtree, classification, control kind, active, posting allowed) and search.</summary>
    [HttpGet("accounts")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<PagedResult<LedgerAccountDto>>>> Accounts(
        [FromQuery] LedgerAccountCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<LedgerAccountDto>>(new SearchLedgerAccounts(criteria, pageNumber, pageSize), cancellationToken));

    /// <summary>All ledger accounts matching the list's filters and order, up to <c>Export:MaxRows</c>. Audited.</summary>
    [HttpGet("accounts/export")]
    [HasPermission(AccountingConfigPermissions.CoaExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<LedgerAccountDto>>>> Export([FromQuery] LedgerAccountCriteria criteria, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<LedgerAccountDto>>(new ExportLedgerAccounts(criteria), cancellationToken));

    [HttpGet("accounts/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<LedgerAccountDto>>> Account(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LedgerAccountDto>(new GetLedgerAccount(id), cancellationToken));

    [HttpPost("accounts")]
    [HasPermission(AccountingConfigPermissions.CoaCreate)]
    public async Task<ActionResult<ApiResponse<LedgerAccountDto>>> CreateAccount([FromBody] LedgerAccountInput account, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<LedgerAccountDto>(new CreateLedgerAccount(account), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/chart/accounts/{created.Id}", created);
    }

    [HttpPut("accounts/{id:guid}")]
    [HasPermission(AccountingConfigPermissions.CoaEdit)]
    public async Task<ActionResult<ApiResponse<LedgerAccountDto>>> UpdateAccount(Guid id, [FromBody] UpdateLedgerAccountRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LedgerAccountDto>(new UpdateLedgerAccount(id, request.Account, request.RowVersion), cancellationToken));

    [HttpPost("accounts/{id:guid}/deactivate")]
    [HasPermission(AccountingConfigPermissions.CoaDeactivate)]
    public async Task<ActionResult<ApiResponse<LedgerAccountDto>>> DeactivateAccount(Guid id, [FromBody] StatusChangeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LedgerAccountDto>(new SetLedgerAccountStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("accounts/{id:guid}/reactivate")]
    [HasPermission(AccountingConfigPermissions.CoaDeactivate)]
    public async Task<ActionResult<ApiResponse<LedgerAccountDto>>> ReactivateAccount(Guid id, [FromBody] StatusChangeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LedgerAccountDto>(new SetLedgerAccountStatus(id, true, request.RowVersion), cancellationToken));

    [HttpGet("templates")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ChartTemplateDto>>>> Templates(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ChartTemplateDto>>(new ListChartTemplates(), cancellationToken));

    /// <summary>Creates every group and account of a template; only while the company has none (409 <c>coa.not_empty</c>).</summary>
    [HttpPost("apply-template")]
    [HasPermission(AccountingConfigPermissions.CoaApplyTemplate)]
    public async Task<ActionResult<ApiResponse<ApplyChartTemplateResultDto>>> ApplyTemplate([FromBody] ApplyTemplateRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ApplyChartTemplateResultDto>(new ApplyChartTemplate(request.TemplateCode), cancellationToken));

    /// <summary>The company's accounting standard (unset fields when none is recorded), the default standard and the standards on offer.</summary>
    [HttpGet("profile")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<ChartProfileDto>>> Profile(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ChartProfileDto>(new GetChartProfile(), cancellationToken));

    /// <summary>Starts an empty chart from scratch with the chosen standard; only while the company has no groups and accounts (409 <c>coa.not_empty</c>).</summary>
    [HttpPost("start-manual")]
    [HasPermission(AccountingConfigPermissions.CoaCreate)]
    public async Task<ActionResult<ApiResponse<ChartProfileDto>>> StartManual([FromBody] AccountingStandardRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ChartProfileDto>(new StartChartManually(request.AccountingStandard), cancellationToken));

    /// <summary>Records the standard of a company whose chart has none recorded yet; once only (409 <c>coa.standard_already_recorded</c>).</summary>
    [HttpPut("profile")]
    [HasPermission(AccountingConfigPermissions.CoaEdit)]
    public async Task<ActionResult<ApiResponse<ChartProfileDto>>> DeclareStandard([FromBody] AccountingStandardRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ChartProfileDto>(new DeclareChartStandard(request.AccountingStandard), cancellationToken));
}
