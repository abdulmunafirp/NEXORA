using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Stamps <see cref="IAuditableEntity"/> creation and modification fields on every save,
/// using the current user (or, without one, the ambient <see cref="SystemActor"/>) and the system clock. Business code
/// never sets these fields.
/// </summary>
public sealed class AuditableEntityInterceptor(ICurrentUser currentUser, TimeProvider timeProvider)
    : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        StampAuditFields(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StampAuditFields(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void StampAuditFields(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var userId = currentUser.UserId ?? SystemActor.Current;

        foreach (var entry in context.ChangeTracker.Entries<IAuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.MarkCreated(now, userId);
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.MarkModified(now, userId);
            }
        }
    }
}
