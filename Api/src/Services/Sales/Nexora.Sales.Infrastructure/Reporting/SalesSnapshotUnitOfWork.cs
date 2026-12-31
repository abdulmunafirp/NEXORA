using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Sales.Application.Reporting;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Returns;
using Nexora.Sales.Infrastructure.Persistence;

namespace Nexora.Sales.Infrastructure.Reporting;

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2–§1.3, E-C12-2): the Sales unit of work. Before each commit it publishes, into the same outbox
/// transaction, <c>SalesDocumentRecordedV1</c> for every invoice or return that became <c>Posted</c> in this commit and
/// <c>SalesOrderSnapshotV1</c> (with a raised <see cref="SalesOrder.SnapshotVersion"/>) for every confirmed order whose order book facts
/// changed – whatever use case, approval answer or message handler made the change, so no path can forget the snapshot.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code constructs it.</remarks>
public sealed class SalesSnapshotUnitOfWork(SalesDbContext context, EfOutboxUnitOfWork<SalesDbContext> inner, IIntegrationEventPublisher publisher) : IUnitOfWork
{
    /// <summary>Columns whose change alone does not change the order book (the Engine's answer, audit and concurrency columns).</summary>
    private static readonly HashSet<string> Ignored =
    [
        nameof(SalesOrder.AccountingStatus), nameof(SalesOrder.JournalId), nameof(SalesOrder.JournalNumber), nameof(SalesOrder.AccountingMessage),
        nameof(SalesOrder.RowVersion), nameof(SalesOrder.SnapshotVersion), nameof(SalesOrder.ModifiedAt), nameof(SalesOrder.ModifiedBy),
    ];

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        context.ChangeTracker.DetectChanges();
        await PublishDocumentsAsync(cancellationToken);
        await PublishOrdersAsync(cancellationToken);
        await inner.SaveChangesAsync(cancellationToken);
    }

    private async Task PublishDocumentsAsync(CancellationToken cancellationToken)
    {
        foreach (var invoice in context.ChangeTracker.Entries<SalesInvoice>().Where(BecamePosted).Select(e => e.Entity).ToList())
        {
            await publisher.PublishAsync(SalesReportingSnapshots.ForInvoice(invoice));
        }

        foreach (var document in context.ChangeTracker.Entries<SalesReturn>().Where(BecamePosted).Select(e => e.Entity).ToList())
        {
            var invoice = await context.Invoices.IgnoreDataScope().Include(i => i.Lines).AsSplitQuery()
                .FirstAsync(i => i.Id == document.InvoiceId && i.OrganizationId == document.OrganizationId, cancellationToken);
            await publisher.PublishAsync(SalesReportingSnapshots.ForReturn(document, invoice));
        }
    }

    private async Task PublishOrdersAsync(CancellationToken cancellationToken)
    {
        var orderIds = new HashSet<Guid>();
        orderIds.UnionWith(context.ChangeTracker.Entries<SalesOrder>().Where(Relevant).Select(e => e.Entity.Id));
        orderIds.UnionWith(context.ChangeTracker.Entries<SalesOrderLine>().Where(Relevant).Select(e => e.Entity.OrderId));
        orderIds.UnionWith(context.ChangeTracker.Entries<SalesOrderRateLock>().Where(Relevant).Select(e => e.Entity.OrderId));
        orderIds.UnionWith(context.ChangeTracker.Entries<SalesOrderAdvance>().Where(Relevant).Select(e => e.Entity.OrderId));
        foreach (var orderId in orderIds)
        {
            var order = await LoadAsync(orderId, cancellationToken);
            if (order?.ConfirmedAt is null)
            {
                continue;
            }

            order.NextSnapshotVersion();
            await publisher.PublishAsync(SalesReportingSnapshots.ForOrder(order));
        }
    }

    /// <summary>The tracked order with its lines and rate locks loaded (loaded from the database when only a child row changed).</summary>
    private async Task<SalesOrder?> LoadAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var entry = context.ChangeTracker.Entries<SalesOrder>().FirstOrDefault(e => e.Entity.Id == orderId);
        if (entry is null)
        {
            return await context.Orders.IgnoreDataScope().Include(o => o.Lines).Include(o => o.RateLocks).AsSplitQuery().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        }

        if (entry.State != EntityState.Added)
        {
            await Ensure(entry.Collection(o => o.Lines), cancellationToken);
            await Ensure(entry.Collection(o => o.RateLocks), cancellationToken);
        }

        return entry.Entity;
    }

    private static async Task Ensure(CollectionEntry collection, CancellationToken cancellationToken)
    {
        if (!collection.IsLoaded)
        {
            await collection.LoadAsync(cancellationToken);
        }
    }

    private static bool BecamePosted<T>(EntityEntry<T> entry)
        where T : class
    {
        var status = entry.Property("Status");
        return (string?)status.CurrentValue == "Posted" && (entry.State == EntityState.Added || (string?)status.OriginalValue != "Posted");
    }

    private static bool Relevant(EntityEntry entry) =>
        entry.State == EntityState.Added
        || (entry.State == EntityState.Modified && entry.Properties.Any(p => p.IsModified && !Ignored.Contains(p.Metadata.Name)));
}
