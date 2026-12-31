namespace Nexora.BuildingBlocks.Application.Reporting;

/// <summary>
/// Phase 4 C12 (E-C12-1): one record of a reporting feed – the owner's record id and the camelCase JSON of the integration event the owner
/// publishes for the same record (gRPC <c>ReportingFeed.ListRecords</c>, OperationalReports.md §1.1).
/// </summary>
/// <param name="Id">Record id (paging key).</param>
/// <param name="Json">The record as JSON.</param>
public sealed record FeedRecordRow(Guid Id, string Json);

/// <summary>One aggregate row of a reporting feed for the Reporting reconciliation (gRPC <c>ReportingFeed.GetTotals</c>).</summary>
/// <param name="Key">Kind-specific key (parts joined by <c>|</c>).</param>
/// <param name="Count">Record count.</param>
/// <param name="Values">Kind-specific sums in the documented order.</param>
public sealed record FeedTotalRow(string Key, long Count, IReadOnlyList<decimal> Values);

/// <summary>
/// Read-only access to the records an operational service serves to the Reporting projections. Every method filters by the given company;
/// callers are service clients (data scope off), never users. One implementation per service over its own tables.
/// </summary>
public interface IReportingFeedReader
{
    /// <summary>The record kinds this service serves (e.g. <c>SalesDocuments</c>, <c>SalesOrders</c>).</summary>
    IReadOnlyCollection<string> Kinds { get; }

    /// <summary>Records of <paramref name="kind"/> in id order after <paramref name="afterId"/>, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<FeedRecordRow>> ListAsync(Guid organizationId, string kind, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>Exactly the given records of the company (unknown ids are left out).</summary>
    Task<IReadOnlyList<FeedRecordRow>> ListByIdsAsync(Guid organizationId, string kind, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Aggregates of <paramref name="kind"/> for the reconciliation.</summary>
    Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(Guid organizationId, string kind, CancellationToken cancellationToken);
}

/// <summary>The record kinds of the reporting feeds (OperationalReports.md §1.1).</summary>
public static class ReportingFeedKinds
{
    public const string SalesDocuments = "SalesDocuments";
    public const string SalesOrders = "SalesOrders";
    public const string PurchaseDocuments = "PurchaseDocuments";

    /// <summary>C12b (Purchasing): karigar metal ledger rows, one record per document.</summary>
    public const string KarigarEntries = "KarigarEntries";

    /// <summary>C12b (Inventory): stock movements, one record per stock document.</summary>
    public const string StockMovements = "StockMovements";

    /// <summary>C12b (Inventory): active board rates.</summary>
    public const string BoardRates = "BoardRates";

    /// <summary>C12b (Inventory reference).</summary>
    public const string Metals = "Metals";

    public const string Purities = "Purities";

    public const string Categories = "Categories";

    public const string Locations = "Locations";

    /// <summary>C12b: the inventory reference kinds (read together).</summary>
    public static IReadOnlyList<string> InventoryReference { get; } = [Metals, Purities, Categories, Locations];
}
