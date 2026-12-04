namespace Nexora.BuildingBlocks.Domain;

/// <summary>
/// Base type for value objects: immutable types compared by their component values.
/// Prefer C# records for simple value objects; use this base when custom equality components are needed.
/// </summary>
public abstract class ValueObject
{
    public override bool Equals(object? obj) =>
        obj is ValueObject other
        && GetType() == other.GetType()
        && GetEqualityComponents().SequenceEqual(other.GetEqualityComponents());

    public override int GetHashCode() =>
        GetEqualityComponents().Aggregate(0, (hash, component) => HashCode.Combine(hash, component));

    /// <summary>Returns the values that define equality for this value object.</summary>
    protected abstract IEnumerable<object?> GetEqualityComponents();
}
