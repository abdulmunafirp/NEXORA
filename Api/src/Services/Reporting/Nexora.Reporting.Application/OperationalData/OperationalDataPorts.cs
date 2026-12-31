using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Sales;

namespace Nexora.Reporting.Application.OperationalData;

/// <summary>
/// Set-based writes of the C12a operational projections (OperationalReports.md OP-R1, OP-R2, OP-R6). Every write runs in a transaction
/// holding the company's <b>operational advisory lock</b>: shared for the consumers, exclusive for the operational loader, so a load
/// page or the final sweep never interleaves with a consumer transaction of the same company.
/// </summary>
public interface IOperationalProjectionWriter
{
    Task<IOperationalWriteScope> BeginAsync(Guid organizationId, bool exclusive, CancellationToken cancellationToken);
}

/// <summary>An open operational write transaction (dispose without commit rolls back).</summary>
public interface IOperationalWriteScope : IAsyncDisposable
{
    /// <summary>
    /// Replaces the document with its lines and tenders (posted documents are immutable – the record is authoritative). The run id is the
    /// load / rebuild run that read the record (its mark), or null for a consumer.
    /// </summary>
    Task UpsertSalesDocumentAsync(Guid organizationId, SalesDocumentRecordedV1 record, Guid? runId, CancellationToken cancellationToken);

    Task UpsertPurchaseDocumentAsync(Guid organizationId, PurchaseDocumentRecordedV1 record, Guid? runId, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the order when its snapshot version is higher than the stored one (newest wins); with <paramref name="force"/> an equal
    /// version is written too (a re-read repairs a damaged row). A run's mark is set even when the stored version is newer.
    /// </summary>
    /// <returns>True when the order was written.</returns>
    Task<bool> UpsertSalesOrderAsync(Guid organizationId, SalesOrderSnapshotV1 record, Guid? runId, bool force, CancellationToken cancellationToken);

    /// <summary>
    /// Consumers: the newest applied operational event time is kept and a company whose operational data is not loaded yet starts its
    /// load (lazy, OP-R7) – atomic SQL on the company row, no tracked entity.
    /// </summary>
    Task TouchAsync(Guid organizationId, DateTimeOffset occurredAt, CancellationToken cancellationToken);

    /// <summary>Loader: deletes the company's rows that the run did not see and that were written before it started (mark and sweep).</summary>
    /// <returns>Rows removed (documents and orders).</returns>
    Task<int> SweepAsync(Guid organizationId, Guid runId, DateTimeOffset startedAt, CancellationToken cancellationToken);

    /// <summary>
    /// C12b: writes the movements of one stock document (immutable records – a re-read rewrites a damaged row). Lines without a movement id
    /// (published before C12b) are skipped.
    /// </summary>
    /// <returns>True when a movement names a metal, purity, category or location Reporting does not know yet (the caller requests the reference re-read).</returns>
    Task<bool> UpsertStockMovementsAsync(Guid organizationId, StockMovementRecordedV1 record, Guid? runId, CancellationToken cancellationToken);

    /// <summary>C12b: writes the karigar metal ledger entries of one Purchasing document.</summary>
    Task UpsertKarigarEntriesAsync(Guid organizationId, KarigarMetalEntriesRecordedV1 record, Guid? runId, CancellationToken cancellationToken);

    /// <summary>C12b: writes an active board rate.</summary>
    Task UpsertBoardRateAsync(Guid organizationId, BoardRateChangedV1 record, Guid? runId, CancellationToken cancellationToken);

    /// <summary>C12b: writes an Inventory reference row read from the owner's feed (stamped now – newer than any event already applied).</summary>
    Task UpsertMetalAsync(Guid organizationId, InventoryMetalRecordV1 record, Guid? runId, CancellationToken cancellationToken);

    Task UpsertPurityAsync(Guid organizationId, InventoryPurityRecordV1 record, Guid? runId, CancellationToken cancellationToken);

    Task UpsertCategoryAsync(Guid organizationId, InventoryCategoryRecordV1 record, Guid? runId, CancellationToken cancellationToken);

    Task UpsertLocationAsync(Guid organizationId, InventoryLocationRecordV1 record, Guid? runId, CancellationToken cancellationToken);

    /// <summary>
    /// C12b: applies <c>ItemCategoryChangedV1</c> – code, kind, HSN and active of a category when the event is newer than the stored row; a
    /// category not known yet is inserted with its code as the name until the re-read brings the name.
    /// </summary>
    Task ApplyCategoryChangeAsync(Guid organizationId, ItemCategoryChangedV1 change, CancellationToken cancellationToken);

    /// <summary>C12b: adds a record kind to the company's operational re-read request (atomic SQL on the company row).</summary>
    Task RequestResyncAsync(Guid organizationId, string kind, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Replaces the company's tax-region names.</summary>
    Task ReplaceTaxRegionsAsync(Guid organizationId, IReadOnlyList<TaxRegionFact> regions, CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>A tax region (GST state / union territory) as Accounting Configuration answers it.</summary>
public sealed record TaxRegionFact(string Code, string Name);

/// <summary>One page of a reporting feed.</summary>
public sealed record FeedRecordsPage(IReadOnlyList<FeedRecordRow> Records, Guid? LastId, bool HasMore);

/// <summary>
/// The owners' reporting feeds (gRPC <c>ReportingFeed</c> of Sales and Purchasing, service token) and the tax regions of Accounting
/// Configuration – read only by the operational loader and the reconciliation, never by message handlers.
/// </summary>
public interface IOperationalFeeds
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The owner is not configured or did not answer.</exception>
    Task<FeedRecordsPage> ListAsync(string kind, Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The owner is not configured or did not answer.</exception>
    Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(string kind, Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<IReadOnlyList<TaxRegionFact>> TaxRegionsAsync(CancellationToken cancellationToken);

    /// <summary>The owning service of a record kind (for messages).</summary>
    static string OwnerOf(string kind) => kind switch
    {
        ReportingFeedKinds.PurchaseDocuments or ReportingFeedKinds.KarigarEntries => "Purchasing",
        ReportingFeedKinds.StockMovements or ReportingFeedKinds.BoardRates or ReportingFeedKinds.Metals or ReportingFeedKinds.Purities or ReportingFeedKinds.Categories
            or ReportingFeedKinds.Locations => "Inventory",
        _ => "Sales",
    };
}
