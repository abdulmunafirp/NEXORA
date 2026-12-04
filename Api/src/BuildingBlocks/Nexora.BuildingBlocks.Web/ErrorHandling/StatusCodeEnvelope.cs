using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security;

namespace Nexora.BuildingBlocks.Web.ErrorHandling;

/// <summary>
/// Gives error responses that were produced without a body (authentication challenges, authorization failures,
/// unmatched routes, Ocelot-generated statuses) the standard <c>{ success, statusCode, data, message, errors[] }</c>
/// envelope. Responses that already have a body, and gRPC calls, are left untouched.
/// </summary>
public static class StatusCodeEnvelope
{
    private const string GrpcContentType = "application/grpc";

    public static IApplicationBuilder UseNexoraStatusCodeEnvelope(this IApplicationBuilder app) =>
        app.UseStatusCodePages(context => WriteEnvelopeAsync(context.HttpContext));

    private static Task WriteEnvelopeAsync(HttpContext httpContext)
    {
        var request = httpContext.Request;
        if (request.ContentType?.StartsWith(GrpcContentType, StringComparison.OrdinalIgnoreCase) == true)
        {
            return Task.CompletedTask;
        }

        var statusCode = httpContext.Response.StatusCode;
        if (statusCode == StatusCodes.Status401Unauthorized)
        {
            // Ocelot answers 401 without a body or challenge: same envelope, codes and WWW-Authenticate header as the
            // services' bearer challenge (TOKEN_EXPIRED / UNAUTHENTICATED, IdentityAndAuthentication.md §1.7).
            return BearerChallenge.WriteForCurrentRequestAsync(httpContext);
        }

        var (code, message) = Describe(statusCode);
        var body = ApiResponse.Fail(statusCode, message, [new ApiError(code, message)]);
        return httpContext.Response.WriteAsJsonAsync(body, httpContext.RequestAborted);
    }

    private static (string Code, string Message) Describe(int statusCode) => statusCode switch
    {
        StatusCodes.Status403Forbidden => ("FORBIDDEN", "You do not have permission to perform this action."),
        StatusCodes.Status404NotFound => ("not_found", "The requested resource was not found."),
        StatusCodes.Status405MethodNotAllowed => ("method_not_allowed", "The HTTP method is not allowed for this resource."),
        StatusCodes.Status415UnsupportedMediaType => ("unsupported_media_type", "The request content type is not supported."),
        StatusCodes.Status429TooManyRequests => ("RATE_LIMITED", "Too many requests. Please retry later."),
        StatusCodes.Status502BadGateway => ("bad_gateway", "A downstream service is unavailable. Please try again later."),
        StatusCodes.Status503ServiceUnavailable => ("service_unavailable", "The service is temporarily unavailable. Please try again later."),
        >= 500 => ("server_error", "An unexpected error occurred. Please try again later."),
        _ => ("request_failed", "The request could not be processed."),
    };
}
