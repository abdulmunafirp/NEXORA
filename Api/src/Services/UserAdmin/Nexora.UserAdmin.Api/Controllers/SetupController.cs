using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Setup;
using Wolverine;

namespace Nexora.UserAdmin.Api.Controllers;

/// <summary>Authorization policy of the first-time setup endpoints: only setup-session tokens (claim <c>nexora_setup</c>).</summary>
public static class SetupPolicy
{
    public const string Name = "nexora-setup-session";
}

/// <summary>Body of the first-organisation step: the root enterprise and its first company (decision D5).</summary>
public sealed record SetupOrganizationRequest(SetupUnitInput Enterprise, SetupUnitInput Company);

/// <summary>
/// First-time setup (TemporarySetupAccount.md). Reachable only with a setup-session token of the temporary setup
/// account, and only while it has no organisation. Normal users (System Administrators included) get 403.
/// </summary>
[Route("api/v1/setup")]
[Authorize(Policy = SetupPolicy.Name)]
public sealed class SetupController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Whether setup is open for the caller.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("status")]
    [ProducesResponseType<ApiResponse<SetupStatusDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<SetupStatusDto>>> Status(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SetupStatusDto>(new GetSetupStatus(), cancellationToken));

    /// <summary>
    /// Creates the root enterprise and its first company, assigns the setup account to the company with System
    /// Administrator. Safe to retry with the same codes after an interruption.
    /// </summary>
    /// <param name="request">Enterprise and company details.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="400">Rule violation (codes, currency).</response>
    /// <response code="403">Caller is not the temporary setup account.</response>
    /// <response code="409">Setup already done, or a code is used by another unit.</response>
    [HttpPost("organization")]
    [ProducesResponseType<ApiResponse<SetupOrganizationResult>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<SetupOrganizationResult>>> CreateOrganization([FromBody] SetupOrganizationRequest request, CancellationToken cancellationToken)
    {
        var plan = await bus.InvokeAsync<SetupOrganizationPlan>(new PlanSetupOrganization(request.Enterprise, request.Company), cancellationToken);

        var enterpriseId = plan.ExistingRootId ?? (await bus.InvokeAsync<OrganizationUnitDto>(
            new CreateOrganizationUnit(plan.RootTypeId, null, request.Enterprise.Code, request.Enterprise.Name, request.Enterprise.LegalName, request.Enterprise.RegistrationNumber),
            cancellationToken)).Id;

        var companyId = plan.ExistingCompanyId ?? (await bus.InvokeAsync<OrganizationUnitDto>(
            new CreateOrganizationUnit(plan.CompanyTypeId, enterpriseId, request.Company.Code, request.Company.Name, request.Company.LegalName, request.Company.RegistrationNumber, request.Company.BaseCurrencyCode),
            cancellationToken)).Id;

        var result = await bus.InvokeAsync<SetupOrganizationResult>(new AssignSetupAccountOrganization(companyId), cancellationToken);
        return OkResponse(result with { EnterpriseId = enterpriseId }, "Setup organisation created. Sign in again to continue.");
    }
}

/// <summary>
/// Registers <see cref="SetupPolicy"/>: authenticated only by the opt-in setup-session bearer scheme (same signature,
/// issuer, audience and lifetime checks as the default scheme, without the <c>org</c> requirement) and requiring the
/// <c>nexora_setup</c> claim. A normal token authenticates there but lacks the claim (403); every other endpoint keeps
/// the default scheme, which refuses setup-session tokens (401).
/// </summary>
public static class SetupPolicyRegistration
{
    public static IHostApplicationBuilder AddNexoraSetupPolicy(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraSetupSessionAuthentication();
        builder.Services.AddAuthorizationBuilder().AddPolicy(SetupPolicy.Name, policy => policy
            .AddAuthenticationSchemes(SecurityServiceCollectionExtensions.SetupSessionScheme)
            .RequireAuthenticatedUser()
            .RequireClaim(NexoraClaimTypes.SetupSession, "true"));
        return builder;
    }
}
