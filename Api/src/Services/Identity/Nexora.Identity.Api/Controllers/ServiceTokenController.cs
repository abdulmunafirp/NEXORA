using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.Identity.Infrastructure.Security;

namespace Nexora.Identity.Api.Controllers;

/// <summary>Client-credentials request of an internal service (never logged).</summary>
public sealed record ServiceTokenRequest(
    [Required, StringLength(100, MinimumLength = 1)] string ClientId,
    [Required, StringLength(256, MinimumLength = 1)] string ClientSecret);

/// <summary>
/// Service identity (Phase2B_Overview.md §6.1, P2B-Q17): registered internal clients exchange their secret for a
/// short-lived token with audience <c>nexora-internal</c>, accepted only by internal gRPC methods. Not routed through the
/// gateway; services call Identity directly.
/// </summary>
[ApiController]
[Route("api/auth/service-token")]
[AllowAnonymous]
[Produces("application/json")]
public sealed class ServiceTokenController(ServiceTokenIssuer issuer) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ApiResponse<TokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Issue([FromBody] ServiceTokenRequest request, CancellationToken cancellationToken)
    {
        var token = await issuer.IssueAsync(request.ClientId, request.ClientSecret, cancellationToken);
        return token is null
            ? Unauthorized(ApiResponse.Fail(StatusCodes.Status401Unauthorized, "The client credentials are not valid.", [new ApiError("invalid_client", "The client credentials are not valid.")]))
            : Ok(ApiResponse.Ok(new TokenResponse(token.AccessToken, "Bearer", token.ExpiresIn)));
    }
}
