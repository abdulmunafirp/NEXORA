using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.OperationalData;

namespace Nexora.Reporting.Application.Projections;

/// <summary>
/// C12a consumers of the operational snapshot events (OperationalReports.md OP-R1, OP-R2, OP-R6, task plan §2.2): one transaction per
/// message under the company's shared operational lock – the record is written (documents replaced, orders only when newer), the
/// newest event time kept, a company not loaded yet starts its operational load (the record is stored anyway and confirmed by the
/// load), and the processed-event mark commits in the same transaction. Consumers key on the record id, never on the event id, and
/// never call other services.
/// </summary>
public static class SalesDocumentRecordedHandler
{
    public const string ConsumerName = "reporting.sales-document-recorded";

    public static async Task Handle(
        SalesDocumentRecordedV1 recorded, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (recorded.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(recorded.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.UpsertSalesDocumentAsync(companyId, recorded, null, cancellationToken);
        await scope.TouchAsync(companyId, recorded.OccurredAt, cancellationToken);
        processed.MarkProcessed(recorded.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>C12a: applies <see cref="SalesOrderSnapshotV1"/> – the highest snapshot version wins; an older or equal one changes nothing (OP-R2).</summary>
public static class SalesOrderSnapshotHandler
{
    public const string ConsumerName = "reporting.sales-order-snapshot";

    public static async Task Handle(
        SalesOrderSnapshotV1 snapshot, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (snapshot.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(snapshot.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.UpsertSalesOrderAsync(companyId, snapshot, null, false, cancellationToken);
        await scope.TouchAsync(companyId, snapshot.OccurredAt, cancellationToken);
        processed.MarkProcessed(snapshot.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>C12a: applies <see cref="PurchaseDocumentRecordedV1"/> (bill or purchase return), replacing the projected document.</summary>
public static class PurchaseDocumentRecordedHandler
{
    public const string ConsumerName = "reporting.purchase-document-recorded";

    public static async Task Handle(
        PurchaseDocumentRecordedV1 recorded, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (recorded.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(recorded.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.UpsertPurchaseDocumentAsync(companyId, recorded, null, cancellationToken);
        await scope.TouchAsync(companyId, recorded.OccurredAt, cancellationToken);
        processed.MarkProcessed(recorded.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}
