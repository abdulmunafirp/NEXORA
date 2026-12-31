namespace Nexora.BuildingBlocks.Application.Exceptions;

/// <summary>The requested resource does not exist (HTTP 404).</summary>
public sealed class NotFoundException : Exception
{
    public NotFoundException(string resource, object key)
        : base($"{resource} '{key}' was not found.")
    {
        Resource = resource;
    }

    public NotFoundException()
        : base("The requested resource was not found.")
    {
        Resource = "resource";
    }

    public NotFoundException(string message)
        : base(message)
    {
        Resource = "resource";
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
        Resource = "resource";
    }

    public string Resource { get; }
}

/// <summary>The request conflicts with the current state, for example a duplicate code (HTTP 409).</summary>
public sealed class ConflictException : Exception
{
    public ConflictException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public ConflictException()
        : this("conflict", "The request conflicts with the current state of the resource.")
    {
    }

    public ConflictException(string message)
        : this("conflict", message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = "conflict";
    }

    public ConflictException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>
/// The resource or operation has moved elsewhere for good (HTTP 410), for example a master-data write after the master
/// moved to another service (Phase 4 C1: <c>party.moved</c>). The message names where it went.
/// </summary>
public sealed class GoneException : Exception
{
    public GoneException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public GoneException()
        : this("gone", "The resource is no longer available here.")
    {
    }

    public GoneException(string message)
        : this("gone", message)
    {
    }

    public GoneException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = "gone";
    }

    public string Code { get; }
}

/// <summary>
/// Permissions (or another access fact) could not be determined right now (HTTP 503 <c>AUTHORIZATION_UNAVAILABLE</c>);
/// never treated as granted and not audited as a denial (RolePermissionManagement.md §1.5).
/// </summary>
public sealed class AuthorizationUnavailableException : Exception
{
    public const string Code = "AUTHORIZATION_UNAVAILABLE";

    public AuthorizationUnavailableException()
        : base("Permissions cannot be checked right now. Please try again shortly.")
    {
    }

    public AuthorizationUnavailableException(string message)
        : base(message)
    {
    }

    public AuthorizationUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Another NEXORA service needed for the operation did not answer in time (HTTP 503 <c>dependency_unavailable</c>,
/// Phase2A_Overview.md §3.1, D4). Nothing was changed; the user may retry. Not a business failure: messages are retried.
/// </summary>
public sealed class DependencyUnavailableException : Exception
{
    public const string Code = "dependency_unavailable";

    public DependencyUnavailableException()
        : base("A required service is temporarily unavailable. Please try again shortly.")
    {
    }

    public DependencyUnavailableException(string message)
        : base(message)
    {
    }

    public DependencyUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The authenticated user may not perform the operation on this record (HTTP 403).</summary>
public sealed class ForbiddenAccessException : Exception
{
    /// <summary>Default error code of a 403 answer.</summary>
    public const string DefaultCode = "FORBIDDEN";

    public ForbiddenAccessException()
        : base("You do not have permission to perform this operation.")
    {
    }

    public ForbiddenAccessException(string message)
        : base(message)
    {
    }

    public ForbiddenAccessException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>A 403 with a specific error code (e.g. <c>workflow.initiator_cannot_decide</c>).</summary>
    public ForbiddenAccessException(string message, string code)
        : base(message) => Code = code;

    /// <summary>Error code of the answer.</summary>
    public string Code { get; } = DefaultCode;
}
