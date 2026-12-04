using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using Nexora.BuildingBlocks.Application.Responses;

namespace Nexora.BuildingBlocks.Security;

/// <summary>
/// The 401 response for a missing or rejected access token (IdentityAndAuthentication.md §1.7): standard envelope,
/// error code <c>TOKEN_EXPIRED</c> for an expired token and <c>UNAUTHENTICATED</c> otherwise. The rejection reason
/// is never returned. Used by the JWT bearer challenge (services) and by the status-code envelope (gateway, where
/// Ocelot answers 401 without a body).
/// </summary>
public static class BearerChallenge
{
    public const string TokenExpiredCode = "TOKEN_EXPIRED";
    public const string UnauthenticatedCode = "UNAUTHENTICATED";

    private const string ExpiredMessage = "The access token has expired.";
    private const string UnauthenticatedMessage = "Authentication is required to access this resource.";

    /// <summary>Writes the 401 envelope and the <c>WWW-Authenticate</c> header.</summary>
    public static Task WriteAsync(HttpContext httpContext, Exception? failure)
    {
        var expired = failure is SecurityTokenExpiredException;
        var response = httpContext.Response;
        response.StatusCode = StatusCodes.Status401Unauthorized;
        response.Headers.WWWAuthenticate = expired
            ? "Bearer error=\"invalid_token\", error_description=\"The token expired\""
            : "Bearer";

        var (code, message) = expired ? (TokenExpiredCode, ExpiredMessage) : (UnauthenticatedCode, UnauthenticatedMessage);
        var body = ApiResponse.Fail(StatusCodes.Status401Unauthorized, message, [new ApiError(code, message)]);
        return response.WriteAsJsonAsync(body, httpContext.RequestAborted);
    }

    /// <summary>
    /// Re-reads the bearer authentication result of the current request (cached by the handler) and writes the 401
    /// envelope. For responses produced without a challenge, such as Ocelot's.
    /// </summary>
    public static async Task WriteForCurrentRequestAsync(HttpContext httpContext)
    {
        Exception? failure = null;
        if (!string.IsNullOrEmpty(httpContext.Request.Headers.Authorization))
        {
            var result = await httpContext.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
            failure = result.Failure;
        }

        await WriteAsync(httpContext, failure);
    }
}
