using Microsoft.AspNetCore.Http;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.BuildingBlocks.Security;

/// <summary>
/// <see cref="ICurrentUser"/> read from the validated access token of the current HTTP or gRPC request.
/// Safe to register as a singleton: every property reads the current request through <see cref="IHttpContextAccessor"/>.
/// </summary>
public sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public bool IsAuthenticated => httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated ?? false;

    public string? UserId => FindClaim(NexoraClaimTypes.Subject);

    public Guid? OrganizationId =>
        Guid.TryParse(FindClaim(NexoraClaimTypes.Organization), out var organizationId) ? organizationId : null;

    public string? SessionId => FindClaim(NexoraClaimTypes.Session);

    public string? ClientId => FindClaim(ServiceIdentity.ClientIdClaim);

    private string? FindClaim(string type) =>
        IsAuthenticated ? httpContextAccessor.HttpContext?.User.FindFirst(type)?.Value : null;
}
