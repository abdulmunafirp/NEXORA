using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Application.OldGold;

/// <summary>Filter of the old-gold receipt list (shared list conventions).</summary>
public sealed record OldGoldListFilter(
    string? Search, string? Status, string? Settlement, string? StockStatus, Guid? UnitId, Guid? CustomerId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending,
    int Page, int PageSize);

/// <summary>Filter of the old-gold balance return list (C14b, shared list conventions).</summary>
public sealed record OldGoldReturnListFilter(
    string? Search, string? Status, string? Mode, string? StockStatus, Guid? UnitId, Guid? CustomerId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page,
    int PageSize);

/// <summary>Σ fine weight and carried value of the customer metal balances of a branch and metal (reconciliation check C, C14b).</summary>
public sealed record CustomerMetalValueRow(Guid UnitId, Guid MetalId, decimal FineWeight, decimal CarriedValue);

/// <summary>Filter of the customer metal balances (<c>OpenOnly</c> = fine weight above zero).</summary>
public sealed record MetalBalanceFilter(string? Search, Guid? UnitId, Guid? CustomerId, bool OpenOnly, int Page, int PageSize);

/// <summary>The key of a customer metal balance with the snapshot written on a new row.</summary>
public sealed record MetalBalanceKey(Guid OrganizationId, Guid UnitId, Guid CustomerId, string CustomerName, string CustomerCode, Guid MetalId, string MetalCode);

/// <summary>Old-gold receipts and the customer metal ledger (C14a; branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IOldGoldRepository
{
    void Add(OldGoldReceipt receipt);

    /// <summary>The receipt with its lines (tracked).</summary>
    Task<OldGoldReceipt?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The receipt with its lines, without the data scope (consumers acting for the system).</summary>
    Task<OldGoldReceipt?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The receipt waiting for this Workflow submission (any scope, tracked).</summary>
    Task<OldGoldReceipt?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>Row lock on the receipt inside the open transaction (posting and answers).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<OldGoldReceipt> Items, int Total)> ListAsync(Guid organizationId, OldGoldListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>The save must find the receipt at <paramref name="rowVersion"/>; the header row is always written (modification stamp).</summary>
    void ExpectVersion(OldGoldReceipt receipt, uint rowVersion);

    Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    void AddAccountingEvent(SalesAccountingEvent accountingEvent);

    /// <summary>Forgets the tracked changes (a failed attempt inside a consumer).</summary>
    void ClearChanges();

    /// <summary>
    /// The balance row of the key, created when missing, locked <c>FOR UPDATE</c> until the open transaction ends (tracked) – postings that
    /// change one balance run one at a time.
    /// </summary>
    Task<CustomerMetalBalance> LockBalanceAsync(MetalBalanceKey key, CancellationToken cancellationToken);

    void AddLedgerEntry(CustomerMetalLedgerEntry entry);

    /// <summary>The ledger rows a document wrote (any scope of the document's own read).</summary>
    Task<IReadOnlyList<CustomerMetalLedgerEntry>> LedgerOfSourceAsync(Guid sourceId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<CustomerMetalBalance> Items, int Total)> ListBalancesAsync(Guid organizationId, MetalBalanceFilter filter, int? limit, CancellationToken cancellationToken);

    Task<CustomerMetalBalance?> GetBalanceAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// C14b: the balances of a customer at a branch (one metal when <paramref name="metalId"/> is given), unlocked – the invoice's save-time
    /// check and the drawer's look-up. The caller has checked the branch against the data scope.
    /// </summary>
    Task<IReadOnlyList<CustomerMetalBalance>> CustomerBalancesAsync(Guid organizationId, Guid unitId, Guid customerId, Guid? metalId, CancellationToken cancellationToken);

    /// <summary>C14b: Σ credited fine weight per metal of the posted MetalCredit receipts linked to the order (invoice prefill, V21).</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> LinkedFineAsync(Guid organizationId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>The ledger rows of a balance, newest first.</summary>
    Task<IReadOnlyList<CustomerMetalLedgerEntry>> LedgerAsync(Guid balanceId, CancellationToken cancellationToken);

    /// <summary>
    /// Cash paid to the owner on the date for old gold (cash PayOut receipts submitted or posted, every branch; C14b: and cash balance returns);
    /// the document <paramref name="exceptId"/> left out.
    /// </summary>
    Task<decimal> CashPaidOutAsync(Guid organizationId, CashOwner owner, DateOnly date, Guid exceptId, CancellationToken cancellationToken);

    // ---- C14b: old-gold balance returns (same data-scope rules as the receipts) ------------------------------------------------------------

    void AddReturn(OldGoldReturn document);

    /// <summary>The return with its lines (tracked).</summary>
    Task<OldGoldReturn?> GetReturnAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The return with its lines, without the data scope (consumers acting for the system).</summary>
    Task<OldGoldReturn?> GetReturnAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The return waiting for this Workflow submission (any scope, tracked).</summary>
    Task<OldGoldReturn?> GetReturnBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>Row lock on the return inside the open transaction (posting and answers).</summary>
    Task LockReturnAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<OldGoldReturn> Items, int Total)> ListReturnsAsync(Guid organizationId, OldGoldReturnListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>The save must find the return at <paramref name="rowVersion"/>; the header row is always written (modification stamp).</summary>
    void ExpectReturnVersion(OldGoldReturn document, uint rowVersion);

    /// <summary>
    /// Σ fine weight of the customer's other returns of the balance key still waiting (Draft is not counted; Submitted is): <i>Post</i> keeps the
    /// sum of the waiting returns within the balance.
    /// </summary>
    Task<decimal> PendingReturnFineAsync(Guid organizationId, Guid unitId, Guid customerId, Guid metalId, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>C14b: Σ fine weight and carried value of every customer metal balance per branch and metal, without the data scope (check C).</summary>
    Task<IReadOnlyList<CustomerMetalValueRow>> CarriedValuesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the company ever used old gold (Reporting check C "not applicable"): any old-gold receipt (paid immediately or credited), balance
    /// return or invoice with an old-gold tender that was posted – later cancelled or reversed ones included – or any customer metal ledger row.
    /// </summary>
    Task<bool> HasActivityAsync(Guid organizationId, CancellationToken cancellationToken);
}
