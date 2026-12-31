using Nexora.Purchasing.Domain.JobWork;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>Filter of the job order list (shared list conventions).</summary>
public sealed record JobOrderListFilter(
    string? Search, string? Status, Guid? UnitId, Guid? PartyId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page, int PageSize);

/// <summary>Filter of the metal issue / return list.</summary>
public sealed record MetalDocumentListFilter(
    string? Search, string? Kind, string? Status, string? StockStatus, Guid? UnitId, Guid? PartyId, Guid? JobOrderId, DateOnly? From, DateOnly? To, string? SortBy,
    bool Descending, int Page, int PageSize);

/// <summary>Filter of the job-work receipt list.</summary>
public sealed record JobReceiptListFilter(
    string? Search, string? Status, string? StockStatus, Guid? UnitId, Guid? PartyId, Guid? JobOrderId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending,
    int Page, int PageSize);

/// <summary>Filter of the fine-gold settlement list.</summary>
public sealed record MetalSettlementListFilter(
    string? Search, string? Status, string? StockStatus, Guid? UnitId, Guid? PartyId, Guid? MetalId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page,
    int PageSize);

/// <summary>
/// Job orders, karigar metal documents, job-work receipts, the karigar metal ledger and balances (Phase4_Database_Design.md §16;
/// branch-scoped: the data-scope filter applies to every read of a request).
/// </summary>
public interface IJobWorkRepository
{
    void Add(JobOrder order);

    void Add(KarigarMetalDocument document);

    void Add(JobReceipt receipt);

    void Add(KarigarMetalLedgerEntry entry);

    Task<JobOrder?> GetOrderAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<JobOrder?> GetOrderAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The job order made for a sales order (C8b; any scope, tracked), or null.</summary>
    Task<JobOrder?> GetOrderBySalesOrderAsync(Guid organizationId, Guid salesOrderId, CancellationToken cancellationToken);

    Task<KarigarMetalDocument?> GetMetalDocumentAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<KarigarMetalDocument?> GetMetalDocumentAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    Task<JobReceipt?> GetReceiptAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<JobReceipt?> GetReceiptAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Row locks inside the open transaction (postings and answers of other services).</summary>
    Task LockOrderAsync(Guid id, CancellationToken cancellationToken);

    Task LockMetalDocumentAsync(Guid id, CancellationToken cancellationToken);

    Task LockReceiptAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The karigar's balance row of the branch and metal, created when missing and locked <c>FOR UPDATE</c> inside the open transaction (one
    /// writer per karigar and metal); tracked.
    /// </summary>
    Task<KarigarMetalBalance> LockBalanceAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>The balance row without a lock (previews); null when the karigar never had metal of the branch and metal.</summary>
    Task<KarigarMetalBalance?> FindBalanceAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, CancellationToken cancellationToken);

    /// <summary>A Draft or Posted receipt of the order exists.</summary>
    Task<bool> HasLiveReceiptsAsync(Guid orderId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<JobOrder> Items, int Total)> ListOrdersAsync(Guid organizationId, JobOrderListFilter filter, int? limit, CancellationToken cancellationToken);

    Task<(IReadOnlyList<KarigarMetalDocument> Items, int Total)> ListMetalDocumentsAsync(
        Guid organizationId, MetalDocumentListFilter filter, int? limit, CancellationToken cancellationToken);

    Task<(IReadOnlyList<JobReceipt> Items, int Total)> ListReceiptsAsync(Guid organizationId, JobReceiptListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>Balances of the company (branch scope applies), optionally of one branch, karigar or metal.</summary>
    Task<IReadOnlyList<KarigarMetalBalance>> ListBalancesAsync(Guid organizationId, Guid? unitId, Guid? partyId, Guid? metalId, CancellationToken cancellationToken);

    /// <summary>Ledger rows of a karigar (branch scope applies), oldest first.</summary>
    Task<IReadOnlyList<KarigarMetalLedgerEntry>> ListLedgerAsync(
        Guid organizationId, Guid partyId, Guid? unitId, Guid? metalId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    /// <summary>Σ debit − Σ credit of the karigar's rows before <paramref name="before"/> (opening balance of a ledger view).</summary>
    Task<decimal> LedgerBalanceBeforeAsync(Guid organizationId, Guid partyId, Guid unitId, Guid metalId, DateOnly before, CancellationToken cancellationToken);

    void ExpectVersion(JobOrder order, uint rowVersion);

    void ExpectVersion(KarigarMetalDocument document, uint rowVersion);

    void ExpectVersion(JobReceipt receipt, uint rowVersion);

    Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    void ClearChanges();

    // ---- Fine-gold settlements (C7b, §16.6) ------------------------------------------------------------------------

    void Add(MetalSettlement settlement);

    Task<MetalSettlement?> GetSettlementAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<MetalSettlement?> GetSettlementAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    Task LockSettlementAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<MetalSettlement> Items, int Total)> ListSettlementsAsync(
        Guid organizationId, MetalSettlementListFilter filter, int? limit, CancellationToken cancellationToken);

    void ExpectVersion(MetalSettlement settlement, uint rowVersion);
}
