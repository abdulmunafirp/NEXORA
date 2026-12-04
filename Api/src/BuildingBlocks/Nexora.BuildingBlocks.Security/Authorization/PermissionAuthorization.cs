using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>
/// Requires a permission on a controller, action or gRPC method, for example
/// <c>[HasPermission("accounts.journal.post")]</c>. Permission keys follow <c>{module}.{resource}.{action}</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class HasPermissionAttribute(string permission) : AuthorizeAttribute(PermissionPolicy.Prefix + permission)
{
    public string Permission { get; } = permission;
}

/// <summary>Naming of dynamically created permission policies.</summary>
public static class PermissionPolicy
{
    public const string Prefix = "permission:";
}

/// <summary>Authorization requirement for a single permission key.</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>Result of a permission check (RolePermissionManagement.md §1.5).</summary>
public enum PermissionDecision
{
    /// <summary>The user holds the permission in the token's organisation.</summary>
    Granted,

    /// <summary>The user does not hold it (403, audited).</summary>
    Denied,

    /// <summary>
    /// Neither the cache nor the permission service could answer. The request fails with 503
    /// <c>AUTHORIZATION_UNAVAILABLE</c>; it is never treated as granted, and not audited as a denial.
    /// </summary>
    Unavailable,
}

/// <summary>Decides whether a user holds a permission in the organisation of their access token.</summary>
public interface IPermissionEvaluator
{
    Task<PermissionDecision> EvaluateAsync(ClaimsPrincipal user, string permission, CancellationToken cancellationToken);
}

/// <summary>Fail-closed default (e.g. the gateway, which authorizes per route and declares no permissions).</summary>
public sealed class DenyAllPermissionEvaluator : IPermissionEvaluator
{
    public Task<PermissionDecision> EvaluateAsync(ClaimsPrincipal user, string permission, CancellationToken cancellationToken) =>
        Task.FromResult(PermissionDecision.Denied);
}

/// <summary>
/// Grants every permission to any authenticated user. Only registered with <c>Security:DevelopmentGrantAll=true</c>
/// in the Development environment (off by default); refused anywhere else.
/// </summary>
public sealed class DevelopmentPermissionEvaluator : IPermissionEvaluator
{
    public Task<PermissionDecision> EvaluateAsync(ClaimsPrincipal user, string permission, CancellationToken cancellationToken) =>
        Task.FromResult(user.Identity?.IsAuthenticated == true ? PermissionDecision.Granted : PermissionDecision.Denied);
}

/// <summary>Creates permission policies on demand for <see cref="HasPermissionAttribute"/>.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[PermissionPolicy.Prefix.Length..];
        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();
    }
}

/// <summary>
/// Evaluates <see cref="PermissionRequirement"/> through <see cref="IPermissionEvaluator"/>. A denied or unavailable
/// decision is noted on the request (<see cref="PermissionOutcome"/>) so the result handler can answer 403 + audit or
/// 503 (<see cref="PermissionAuthorizationResultHandler"/>).
/// </summary>
public sealed class PermissionAuthorizationHandler(IPermissionEvaluator evaluator, IHttpContextAccessor httpContextAccessor)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var httpContext = context.Resource as HttpContext ?? httpContextAccessor.HttpContext;
        var decision = await evaluator.EvaluateAsync(context.User, requirement.Permission, httpContext?.RequestAborted ?? CancellationToken.None);
        if (decision == PermissionDecision.Granted)
        {
            context.Succeed(requirement);
            return;
        }

        if (httpContext is not null)
        {
            PermissionOutcome.Record(httpContext, requirement.Permission, decision);
        }

        context.Fail(new AuthorizationFailureReason(this, $"Permission '{requirement.Permission}' {decision.ToString().ToLowerInvariant()}."));
    }
}

/// <summary>The first failed permission check of a request (one denial audit per request, §1.6).</summary>
public sealed record PermissionOutcome(string Permission, PermissionDecision Decision)
{
    private const string ItemKey = "nexora.permission-outcome";

    /// <summary>Notes a failed check; an unavailable decision wins over a denial (503 rather than a false 403).</summary>
    public static void Record(HttpContext httpContext, string permission, PermissionDecision decision)
    {
        if (Get(httpContext) is { Decision: PermissionDecision.Unavailable })
        {
            return;
        }

        if (Get(httpContext) is null || decision == PermissionDecision.Unavailable)
        {
            httpContext.Items[ItemKey] = new PermissionOutcome(permission, decision);
        }
    }

    public static PermissionOutcome? Get(HttpContext httpContext) =>
        httpContext.Items.TryGetValue(ItemKey, out var value) ? value as PermissionOutcome : null;
}
