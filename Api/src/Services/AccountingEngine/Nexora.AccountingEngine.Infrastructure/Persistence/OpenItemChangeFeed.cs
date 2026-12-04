using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// Publishes <see cref="OpenItemChangedV1"/> for every open item a transaction created or changed (ReportingProjections.md
/// §1.2). Instead of a call at each place that touches open items (posting, voucher allocations, allocation create /
/// reverse, journal reversal, year re-open), the change tracker is read at the two points where open-item changes are
/// written: the unit of work (<see cref="EngineUnitOfWork"/>) and the posting transaction's flush. The newest state of
/// each item is published once per commit; its <see cref="OpenItem.ChangeVersion"/> lets the Reporting service ignore
/// duplicates and older states.
/// <para>Phase 3 C5 (E-C5-1): allocations are captured the same way – <see cref="AllocationChangedV1"/> version 1 when created,
/// 2 when reversed. The event is built when it is queued, so an allocation flushed inside the posting transaction carries
/// its stored creation time; one queued before its first save carries the current time (same UTC date in practice).</para>
/// </summary>
/// <remarks>Scoped (one per request or consumer scope). Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OpenItemChangeFeed(IIntegrationEventPublisher publisher, TimeProvider time)
{
    private readonly Dictionary<Guid, Pending> _pending = [];
    private readonly Dictionary<Guid, PendingAllocation> _allocations = [];

    /// <summary>Remembers the current state of every added or modified open item (call before the changes are saved).</summary>
    public void Capture(ChangeTracker tracker)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        tracker.DetectChanges();
        foreach (var entry in tracker.Entries<OpenItem>().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var item = entry.Entity;
            if (_pending.TryGetValue(item.Id, out var known) && known.Event.Version >= item.ChangeVersion)
            {
                continue;
            }

            _pending[item.Id] = new Pending(ToEvent(item), Published: false);
        }

        foreach (var entry in tracker.Entries<Allocation>().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var version = entry.Entity.IsReversed ? 2 : 1;
            if (_allocations.TryGetValue(entry.Entity.Id, out var known) && known.Version >= version)
            {
                continue;
            }

            _allocations[entry.Entity.Id] = new PendingAllocation(entry.Entity, version, Published: false);
        }
    }

    /// <summary>Queues the captured states that are not in the outbox yet (same transaction as the change).</summary>
    public async Task PublishPendingAsync()
    {
        foreach (var (id, pending) in _pending.Where(p => !p.Value.Published).ToList())
        {
            await publisher.PublishAsync(pending.Event);
            _pending[id] = pending with { Published = true };
        }

        foreach (var (id, pending) in _allocations.Where(p => !p.Value.Published).ToList())
        {
            var a = pending.Allocation;
            await publisher.PublishAsync(new AllocationChangedV1(
                a.Id, a.PartyId, a.DebitOpenItemId, a.CreditOpenItemId, a.Amount, a.Source, a.JournalId,
                a.CreatedAt == default ? time.GetUtcNow() : a.CreatedAt, a.ReversedAt, pending.Version)
            {
                OrganizationId = a.OrganizationId,
            });
            _allocations[id] = pending with { Published = true };
        }
    }

    private static OpenItemChangedV1 ToEvent(OpenItem item) => new(
        item.Id, item.OrganizationUnitId, item.PartyId, item.LedgerAccountId, item.JournalId, item.JournalNumber, item.Kind, item.Side,
        item.DocumentRef, item.DocumentDate, item.DueDate, item.OriginalAmount, item.OpenAmount, item.Status, item.ChangeVersion)
    {
        OrganizationId = item.OrganizationId,
    };

    private sealed record Pending(OpenItemChangedV1 Event, bool Published);

    private sealed record PendingAllocation(Allocation Allocation, int Version, bool Published);
}

/// <summary>
/// The Engine's unit of work: before the outbox commit it adds the open-item change events of this transaction
/// (<see cref="OpenItemChangeFeed"/>), then commits business data and events together (transactional outbox).
/// </summary>
/// <remarks>Replaces the building block's registration of <see cref="IUnitOfWork"/> in the Engine.</remarks>
public sealed class EngineUnitOfWork(EfOutboxUnitOfWork<AccountingEngineDbContext> inner, AccountingEngineDbContext context, OpenItemChangeFeed openItems) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        openItems.Capture(context.ChangeTracker);
        await openItems.PublishPendingAsync();
        await inner.SaveChangesAsync(cancellationToken);
    }
}
