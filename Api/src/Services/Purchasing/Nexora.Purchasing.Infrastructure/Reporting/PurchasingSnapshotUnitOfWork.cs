using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Purchasing.Application.Reporting;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Returns;
using Nexora.Purchasing.Infrastructure.Persistence;

namespace Nexora.Purchasing.Infrastructure.Reporting;

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2, E-C12-3): the Purchasing unit of work. Before each commit it publishes, into the same outbox
/// transaction, <c>PurchaseDocumentRecordedV1</c> for every supplier bill or purchase return that became <c>Posted</c> in this commit –
/// whether posted directly or by an approval answer. C12b (§1.4): <c>KarigarMetalEntriesRecordedV1</c> for the karigar metal ledger rows added in
/// this commit, one event per document.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code constructs it.</remarks>
public sealed class PurchasingSnapshotUnitOfWork(PurchasingDbContext context, EfOutboxUnitOfWork<PurchasingDbContext> inner, IIntegrationEventPublisher publisher)
    : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        context.ChangeTracker.DetectChanges();
        foreach (var bill in context.ChangeTracker.Entries<PurchaseBill>().Where(BecamePosted).Select(e => e.Entity).ToList())
        {
            await publisher.PublishAsync(PurchaseReportingSnapshots.ForBill(bill));
        }

        foreach (var document in context.ChangeTracker.Entries<PurchaseReturn>().Where(BecamePosted).Select(e => e.Entity).ToList())
        {
            var bill = context.ChangeTracker.Entries<PurchaseBill>().Select(e => e.Entity).FirstOrDefault(b => b.Id == document.BillId && b.Lines.Count > 0)
                ?? await context.Bills.IgnoreDataScope().AsNoTracking().Include(b => b.Lines).AsSplitQuery()
                    .FirstAsync(b => b.Id == document.BillId && b.OrganizationId == document.OrganizationId, cancellationToken);
            await publisher.PublishAsync(PurchaseReportingSnapshots.ForReturn(document, bill));
        }

        foreach (var document in context.ChangeTracker.Entries<KarigarMetalLedgerEntry>().Where(e => e.State == EntityState.Added).Select(e => e.Entity)
                     .GroupBy(e => e.DocumentId).ToList())
        {
            await publisher.PublishAsync(PurchaseReportingSnapshots.ForKarigarEntries(document.ToList()));
        }

        await inner.SaveChangesAsync(cancellationToken);
    }

    private static bool BecamePosted<T>(EntityEntry<T> entry)
        where T : class
    {
        var status = entry.Property("Status");
        return (string?)status.CurrentValue == BillStatuses.Posted && (entry.State == EntityState.Added || (string?)status.OriginalValue != BillStatuses.Posted);
    }
}
