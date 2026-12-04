using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Responses;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>A denied permission check, as recorded in the audit trail (RolePermissionManagement.md §1.6).</summary>
/// <param name="Permission">The required permission.</param>
/// <param name="Method">HTTP method (<c>POST</c> for gRPC).</param>
/// <param name="Route">Route template, or the gRPC method path; never the concrete URL with ids or query values.</param>
public sealed record PermissionDenial(string Permission, string Method, string Route);

/// <summary>Records a denied permission check (implemented over the service's outbox by the messaging building block).</summary>
public interface IPermissionDenialRecorder
{
    Task RecordAsync(PermissionDenial denial, CancellationToken cancellationToken);
}

/// <summary>
/// Turns a failed permission check into the response (RolePermissionManagement.md §1.5–§1.6):
/// <list type="bullet">
/// <item>Unavailable → 503 <c>AUTHORIZATION_UNAVAILABLE</c> (gRPC: <c>Unavailable</c>); logged, not audited.</item>
/// <item>Denied → one <c>authz.permission.denied</c> audit record, then the normal 403 (<c>FORBIDDEN</c> envelope).</item>
/// </list>
/// Everything else (401 challenges, other policies) is left to the default handler.
/// </summary>
public sealed partial class PermissionAuthorizationResultHandler(ILogger<PermissionAuthorizationResultHandler> logger)
    : IAuthorizationMiddlewareResultHandler
{
    public const string UnavailableCode = "AUTHORIZATION_UNAVAILABLE";
    public const string UnavailableMessage = "Permissions cannot be checked right now. Please try again shortly.";

    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        var outcome = authorizeResult.Forbidden ? PermissionOutcome.Get(context) : null;
        if (outcome is { Decision: PermissionDecision.Unavailable })
        {
            await WriteUnavailableAsync(context);
            return;
        }

        if (outcome is { Decision: PermissionDecision.Denied })
        {
            await RecordDenialAsync(context, outcome.Permission);
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }

    private static Task WriteUnavailableAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        if (IsGrpc(context))
        {
            return Task.CompletedTask; // HTTP 503 → gRPC status Unavailable
        }

        var body = ApiResponse.Fail(StatusCodes.Status503ServiceUnavailable, UnavailableMessage, [new ApiError(UnavailableCode, UnavailableMessage)]);
        return context.Response.WriteAsJsonAsync(body, context.RequestAborted);
    }

    private async Task RecordDenialAsync(HttpContext context, string permission)
    {
        var recorder = context.RequestServices.GetService<IPermissionDenialRecorder>();
        var denial = new PermissionDenial(permission, context.Request.Method, RouteOf(context));
        LogDenied(logger, permission, denial.Method, denial.Route);
        if (recorder is null)
        {
            return;
        }

        try
        {
            await recorder.RecordAsync(denial, context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The 403 stands; the missing audit record is visible in the error log.
            LogAuditFailed(logger, permission, ex);
        }
    }

    private static string RouteOf(HttpContext context) =>
        context.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } template }
            ? (template.StartsWith('/') ? template : "/" + template)
            : context.Request.Path.Value ?? string.Empty;

    private static bool IsGrpc(HttpContext context) =>
        context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true;

    [LoggerMessage(Level = LogLevel.Information, Message = "Permission {Permission} denied for {Method} {Route}.")]
    private static partial void LogDenied(ILogger logger, string permission, string method, string route);

    [LoggerMessage(Level = LogLevel.Error, Message = "The denial of {Permission} could not be audited.")]
    private static partial void LogAuditFailed(ILogger logger, string permission, Exception exception);
}
