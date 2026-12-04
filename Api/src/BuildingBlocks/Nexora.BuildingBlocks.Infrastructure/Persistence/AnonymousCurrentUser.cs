using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Fallback <see cref="ICurrentUser"/> for processes without an HTTP request context (for example background workers).
/// Web hosts replace it with the token-based implementation from the Security building block.
/// </summary>
public sealed class AnonymousCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;

    public string? UserId => null;

    public Guid? OrganizationId => null;

    public string? SessionId => null;
}
