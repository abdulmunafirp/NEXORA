namespace Nexora.BuildingBlocks.Domain;

/// <summary>
/// Root entity of an aggregate. Only aggregate roots are loaded and saved through repositories,
/// and they enforce the invariants of everything inside the aggregate boundary.
/// </summary>
/// <typeparam name="TId">Type of the aggregate identifier.</typeparam>
public abstract class AggregateRoot<TId> : Entity<TId>
    where TId : notnull
{
    protected AggregateRoot()
    {
    }

    protected AggregateRoot(TId id)
        : base(id)
    {
    }
}

/// <summary>
/// Aggregate root that carries creation and modification audit fields.
/// The fields are stamped by the persistence layer, never by business code.
/// </summary>
/// <typeparam name="TId">Type of the aggregate identifier.</typeparam>
public abstract class AuditableAggregateRoot<TId> : AggregateRoot<TId>, IAuditableEntity
    where TId : notnull
{
    protected AuditableAggregateRoot()
    {
    }

    protected AuditableAggregateRoot(TId id)
        : base(id)
    {
    }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    void IAuditableEntity.MarkCreated(DateTimeOffset at, string? by)
    {
        CreatedAt = at;
        CreatedBy = by;
    }

    void IAuditableEntity.MarkModified(DateTimeOffset at, string? by)
    {
        ModifiedAt = at;
        ModifiedBy = by;
    }
}
