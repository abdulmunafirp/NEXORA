namespace Nexora.BuildingBlocks.Domain;

/// <summary>
/// Raised when a business rule or invariant is violated. Mapped to HTTP 422 by the web layer.
/// </summary>
public class DomainException : Exception
{
    public DomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public DomainException()
        : this("domain.rule_violation", "A business rule was violated.")
    {
    }

    public DomainException(string message)
        : this("domain.rule_violation", message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = "domain.rule_violation";
    }

    /// <summary>Stable, machine-readable error code (for example <c>sample.name_required</c>).</summary>
    public string Code { get; }
}
