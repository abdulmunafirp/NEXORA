using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Controllers;

/// <summary>
/// Accounting facts of the active organisation (ChartOfAccounts.md §1.1): whether it is an active company that can hold a
/// Chart of Accounts, and its base currency. The Accounts screens use it to show the right state.
/// </summary>
[Route("api/v1/accounts/chart")]
public sealed class AccountingContextController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("context")]
    [HasPermission(AccountingConfigPermissions.CoaView)]
    public async Task<ActionResult<ApiResponse<AccountingContextDto>>> Context(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AccountingContextDto>(new GetAccountingContext(), cancellationToken));
}
