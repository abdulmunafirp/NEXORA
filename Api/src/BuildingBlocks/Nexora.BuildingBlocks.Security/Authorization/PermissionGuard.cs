using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>
/// <see cref="IPermissionGuard"/> over the service's <see cref="IPermissionEvaluator"/> for the current request's user:
/// granted → returns; denied → one <c>authz.permission.denied</c> audit record (as for <c>[HasPermission]</c>) and
/// <see cref="ForbiddenAccessException"/>; unavailable → <see cref="AuthorizationUnavailableException"/> (503).
/// The evaluator is taken from the request's services: it depends on a gRPC client registered by a factory, which
/// Wolverine's generated handler code cannot construct (service location is not allowed there).
/// </summary>
public sealed partial class PermissionGuard(IHttpContextAccessor httpContextAccessor, ILogger<PermissionGuard> logger) : IPermissionGuard
{
    public async Task EnsureAsync(string permission, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var evaluator = context.RequestServices.GetRequiredService<IPermissionEvaluator>();
        var decision = await evaluator.EvaluateAsync(context.User, permission, cancellationToken);
        if (decision == PermissionDecision.Granted)
        {
            return;
        }

        if (decision == PermissionDecision.Unavailable)
        {
            throw new AuthorizationUnavailableException();
        }

        await RecordAsync(context, permission, cancellationToken);
        throw new ForbiddenAccessException($"The permission '{permission}' is required.");
    }

    private async Task RecordAsync(HttpContext context, string permission, CancellationToken cancellationToken)
    {
        var route = context.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } template }
            ? (template.StartsWith('/') ? template : "/" + template)
            : context.Request.Path.Value ?? string.Empty;
        LogDenied(logger, permission, context.Request.Method, route);
        if (context.RequestServices.GetService<IPermissionDenialRecorder>() is not { } recorder)
        {
            return;
        }

        try
        {
            await recorder.RecordAsync(new PermissionDenial(permission, context.Request.Method, route), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAuditFailed(logger, permission, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Permission {Permission} denied for {Method} {Route} (use-case check).")]
    private static partial void LogDenied(ILogger logger, string permission, string method, string route);

    [LoggerMessage(Level = LogLevel.Error, Message = "The denial of {Permission} could not be audited.")]
    private static partial void LogAuditFailed(ILogger logger, string permission, Exception exception);
}
