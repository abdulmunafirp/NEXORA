using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// A DbContext whose entities are filtered by the data scope (DataAccessScopes.md §1.2). Implement it, take
/// <see cref="IDataScope"/> in the constructor and call <see cref="DataScopeFilters.ApplyNexoraDataScopeFilters"/> at the end
/// of <c>OnModelCreating</c>.
/// </summary>
public interface IDataScopedDbContext
{
    /// <summary>The values the query filters read; evaluated per query (EF Core parameterises DbContext members).</summary>
    DataScopeFilterValues DataScopeFilter { get; }
}

/// <summary>Values of the current request's data scope in the shape the EF Core query filters use.</summary>
public sealed class DataScopeFilterValues(IDataScope? scope)
{
    /// <summary>The request's data scope (null only in design-time contexts, which never query).</summary>
    public IDataScope? Scope => scope;

    public bool Bypass => scope?.IsIgnored ?? false;

    public bool Granted => scope?.Current.Granted ?? false;

    public Guid OrganizationId => scope?.Current.OrganizationId ?? Guid.Empty;

    public bool AllUnits => scope?.Current.AllUnits ?? false;

    public List<Guid> UnitIds => scope?.Current.UnitIds.ToList() ?? [];

    public bool OwnOnly => scope?.Current.OwnOnly ?? false;

    public bool AssignedOnly => scope?.Current.AssignedOnly ?? false;

    public Guid UserId => scope?.Current.UserId ?? Guid.Empty;

    /// <summary>The user id as stored in <c>created_by</c> (the token subject, a GUID string).</summary>
    public string OwnerKey => UserId.ToString();
}

/// <summary>EF Core global query filters for the data-scope markers (DataAccessScopes.md §1.2).</summary>
public static class DataScopeFilters
{
    /// <summary>Name of the query filter; <see cref="IgnoreDataScope{T}"/> switches only this filter off.</summary>
    public const string FilterName = "nexora-data-scope";

    private static readonly MethodInfo ContainsGuid = typeof(Enumerable).GetMethods()
        .Single(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2)
        .MakeGenericMethod(typeof(Guid));

    /// <summary>
    /// Adds the data-scope filter to every root entity implementing <see cref="IOrganizationScoped"/>,
    /// <see cref="IOwnedRecord"/> or <see cref="IAssignedRecord"/>:
    /// <code>
    /// bypass OR (granted AND organization_id = active org
    ///            AND (all units OR organization_unit_id IN allowed units)
    ///            AND (no own/assigned restriction OR (own AND created_by = user) OR (assigned AND assigned_to_user_id = user)))
    /// </code>
    /// A request without a loaded scope sees nothing (fail closed).
    /// </summary>
    public static ModelBuilder ApplyNexoraDataScopeFilters(this ModelBuilder modelBuilder, DbContext context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(context);
        var filterProperty = context.GetType().GetProperty(nameof(IDataScopedDbContext.DataScopeFilter))
            ?? throw new InvalidOperationException($"{context.GetType().Name} must implement {nameof(IDataScopedDbContext)} with a public {nameof(IDataScopedDbContext.DataScopeFilter)} property.");

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => t.BaseType is null && !t.IsOwned()).ToList())
        {
            var clr = entityType.ClrType;
            if (!IsScoped(clr))
            {
                continue;
            }

            // The constant is this context; EF Core replaces it with the executing context and reads the members per query.
            var values = Expression.Property(Expression.Constant(context), filterProperty);
            var entity = Expression.Parameter(clr, "e");
            modelBuilder.Entity(clr).HasQueryFilter(FilterName, Expression.Lambda(Body(clr, entity, values), entity));
        }

        return modelBuilder;
    }

    /// <summary>
    /// Reads without the data-scope filter. Infrastructure code only (e.g. a global uniqueness check); every use is
    /// justified in a comment (DataAccessScopes.md §1.2). Other query filters stay active.
    /// </summary>
    public static IQueryable<T> IgnoreDataScope<T>(this IQueryable<T> query)
        where T : class => query.IgnoreQueryFilters([FilterName]);

    private static bool IsScoped(Type clr) =>
        typeof(IOrganizationScoped).IsAssignableFrom(clr) || typeof(IOwnedRecord).IsAssignableFrom(clr) || typeof(IAssignedRecord).IsAssignableFrom(clr);

    private static Expression Body(Type clr, ParameterExpression entity, Expression values)
    {
        Expression Value(string name) => Expression.Property(values, name);
        Expression body = Value(nameof(DataScopeFilterValues.Granted));
        if (typeof(IOrganizationScoped).IsAssignableFrom(clr))
        {
            body = Expression.AndAlso(body, Expression.Equal(Expression.Property(entity, nameof(IOrganizationScoped.OrganizationId)), Value(nameof(DataScopeFilterValues.OrganizationId))));
        }

        if (typeof(IUnitScoped).IsAssignableFrom(clr))
        {
            var inUnits = Expression.Call(ContainsGuid, Value(nameof(DataScopeFilterValues.UnitIds)), Expression.Property(entity, nameof(IUnitScoped.OrganizationUnitId)));
            body = Expression.AndAlso(body, Expression.OrElse(Value(nameof(DataScopeFilterValues.AllUnits)), inUnits));
        }

        if (RecordRestriction(clr, entity, Value) is { } restriction)
        {
            body = Expression.AndAlso(body, restriction);
        }

        return Expression.OrElse(Value(nameof(DataScopeFilterValues.Bypass)), body);
    }

    /// <summary>Own / assigned records (OR when both apply); only the restrictions the entity has markers for.</summary>
    private static Expression? RecordRestriction(Type clr, ParameterExpression entity, Func<string, Expression> value)
    {
        var flags = new List<Expression>();
        var matches = new List<Expression>();
        if (typeof(IOwnedRecord).IsAssignableFrom(clr))
        {
            var own = value(nameof(DataScopeFilterValues.OwnOnly));
            flags.Add(own);
            matches.Add(Expression.AndAlso(own, Expression.Equal(Expression.Property(entity, nameof(IAuditableEntity.CreatedBy)), value(nameof(DataScopeFilterValues.OwnerKey)))));
        }

        if (typeof(IAssignedRecord).IsAssignableFrom(clr))
        {
            var assigned = value(nameof(DataScopeFilterValues.AssignedOnly));
            flags.Add(assigned);
            var user = Expression.Convert(value(nameof(DataScopeFilterValues.UserId)), typeof(Guid?));
            matches.Add(Expression.AndAlso(assigned, Expression.Equal(Expression.Property(entity, nameof(IAssignedRecord.AssignedToUserId)), user)));
        }

        if (flags.Count == 0)
        {
            return null;
        }

        var restricted = flags.Aggregate(Expression.OrElse);
        return Expression.OrElse(Expression.Not(restricted), matches.Aggregate(Expression.OrElse));
    }
}

/// <summary>
/// Write check of the data scope (DataAccessScopes.md §1.2 step 3): before a save, every added or modified
/// <see cref="IOrganizationScoped"/> entity must belong to the active organisation and, for <see cref="IUnitScoped"/>,
/// to an allowed unit. Otherwise <see cref="DataScopeDeniedException"/> and nothing is written. Skipped inside
/// <see cref="IDataScope.IgnoreDataScope"/> and for contexts that are not <see cref="IDataScopedDbContext"/>.
/// </summary>
public sealed class DataScopeSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Check(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Check(DbContext? context)
    {
        if (context is not IDataScopedDbContext { DataScopeFilter: var values } || values.Bypass)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            if (entry.Entity is IOrganizationScoped scoped && !IsAllowed(values, scoped))
            {
                throw new DataScopeDeniedException(entry.Metadata.ClrType.Name, scoped.OrganizationId, (entry.Entity as IUnitScoped)?.OrganizationUnitId);
            }
        }
    }

    private static bool IsAllowed(DataScopeFilterValues values, IOrganizationScoped scoped) =>
        values.Granted
        && scoped.OrganizationId == values.OrganizationId
        && (scoped is not IUnitScoped unit || values.UnitIds.Contains(unit.OrganizationUnitId));
}
