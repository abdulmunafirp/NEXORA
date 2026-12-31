namespace Nexora.AccountingEngine.Application.Ledger;

/// <summary>A posted GL row with its journal header and line details (gRPC <c>LedgerFeed.GetEntries</c>).</summary>
/// <remarks>Property names match the SQL column aliases of the reader.</remarks>
public sealed class FeedEntryRow
{
    public Guid GlEntryId { get; init; }
    public Guid JournalId { get; init; }
    public string JournalNumber { get; init; } = string.Empty;
    public string JournalType { get; init; } = string.Empty;
    public string? ReversalOfJournalType { get; init; }
    public Guid? ReversalOfJournalId { get; init; }
    public DateOnly PostingDate { get; init; }
    public Guid PeriodId { get; init; }
    public Guid YearId { get; init; }
    public Guid HeaderUnitId { get; init; }
    public Guid UnitId { get; init; }
    public Guid LedgerAccountId { get; init; }
    public int LineNo { get; init; }
    public Guid? PartyId { get; init; }
    public string? DocumentRef { get; init; }
    public string Description { get; init; } = string.Empty;
    public decimal BaseDebit { get; init; }
    public decimal BaseCredit { get; init; }
    public string SourceModule { get; init; } = string.Empty;
    public string? SourceDocumentType { get; init; }
    public string? SourceDocumentId { get; init; }
    public DateTimeOffset PostedAt { get; init; }
    public Guid? PostedByUserId { get; init; }

    // Phase 3 C5 (E-C5-2): journal header details.
    public string? Narration { get; init; }
    public string? VoucherMode { get; init; }
    public Guid? BankAccountId { get; init; }
    public Guid? CounterBankAccountId { get; init; }
    public string? InstrumentNo { get; init; }
    public DateOnly? InstrumentDate { get; init; }
    public string? Payee { get; init; }
    public Guid? HeaderPartyId { get; init; }
}

/// <summary>Phase 3 C5 (E-C5-1): an allocation with its state (gRPC <c>LedgerFeed.GetAllocations</c>); version 1 active, 2 reversed.</summary>
public sealed class FeedAllocationRow
{
    public Guid Id { get; init; }
    public Guid PartyId { get; init; }
    public Guid DebitOpenItemId { get; init; }
    public Guid CreditOpenItemId { get; init; }
    public decimal Amount { get; init; }
    public string Source { get; init; } = string.Empty;
    public Guid? JournalId { get; init; }
    public DateTimeOffset AllocatedAt { get; init; }
    public DateTimeOffset? ReversedAt { get; init; }
    public int Version { get; init; }
}

/// <summary>An open item with its change version (gRPC <c>LedgerFeed.GetOpenItems</c>).</summary>
public sealed class FeedOpenItemRow
{
    public Guid Id { get; init; }
    public Guid UnitId { get; init; }
    public Guid PartyId { get; init; }
    public Guid LedgerAccountId { get; init; }
    public Guid JournalId { get; init; }
    public string JournalNumber { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string Side { get; init; } = string.Empty;
    public string? DocumentRef { get; init; }
    public DateOnly DocumentDate { get; init; }
    public DateOnly DueDate { get; init; }
    public decimal OriginalAmount { get; init; }
    public decimal OpenAmount { get; init; }
    public string Status { get; init; } = string.Empty;
    public int Version { get; init; }
}

/// <summary>A party without its tax id (gRPC <c>LedgerFeed.GetParties</c>).</summary>
public sealed record FeedPartyRow(Guid Id, string PartyType, string Code, string Name, string? Category, bool Active);

/// <summary>Balance totals of one account, branch and period (gRPC <c>LedgerFeed.GetBalances</c>).</summary>
public sealed class FeedBalanceRow
{
    public Guid LedgerAccountId { get; init; }
    public Guid UnitId { get; init; }
    public Guid PeriodId { get; init; }
    public decimal DebitTotal { get; init; }
    public decimal CreditTotal { get; init; }
}

/// <summary>
/// Read-only access to the posted ledger for the Reporting service (ReportingProjections.md §1.2). Every method filters by
/// the given company; pages are ordered by id (UUID v7) so a caller can resume after the last id it received. Callers are
/// service clients (data scope off), never users.
/// </summary>
public interface ILedgerFeedReader
{
    Task<IReadOnlyList<FeedEntryRow>> GetEntriesAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The GL rows of the company with the given ids, in id order; ids of other companies or unknown ids are left out
    /// (C2 remediation: the Reporting rebuild's verified merge).
    /// </summary>
    Task<IReadOnlyList<FeedEntryRow>> GetEntriesByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> glEntryIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<FeedOpenItemRow>> GetOpenItemsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<FeedPartyRow>> GetPartiesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<FeedBalanceRow>> GetBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> periodIds, CancellationToken cancellationToken);

    /// <summary>Number of GL rows of the company and the newest posting time (freshness probe, C2 D1).</summary>
    Task<FeedHeadRow> GetHeadAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Phase 3 C5 (E-C5-1): allocations of the company in id order.</summary>
    Task<IReadOnlyList<FeedAllocationRow>> GetAllocationsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Phase 4 C11b (E-C11-3): processed accounting events of the source modules with a document date in the window, in source
    /// event id order (the operational reconciliation's check D), with the journal number and the event's posting exception.
    /// </summary>
    Task<IReadOnlyList<FeedSourceEventRow>> GetSourceEventsAsync(Guid organizationId, IReadOnlyCollection<string> modules, DateOnly from, DateOnly to, Guid? afterId, int limit,
        CancellationToken cancellationToken);

    /// <summary>Phase 4 C11b: exactly the given processed events of the company (ids of other companies or unknown ids are left out).</summary>
    Task<IReadOnlyList<FeedSourceEventRow>> GetSourceEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> sourceEventIds, CancellationToken cancellationToken);

    /// <summary>
    /// Phase 4 C11b: posted, not reversed automatic journals of the source modules that share module, document type, document id
    /// and event code with another one, for documents dated in the window.
    /// </summary>
    Task<IReadOnlyList<FeedDuplicateJournalRow>> GetDuplicateJournalsAsync(Guid organizationId, IReadOnlyCollection<string> modules, DateOnly from, DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>Phase 4 C11b: Σ debit and credit of every posted GL row of the given accounts (all dates); accounts without rows are left out.</summary>
    Task<IReadOnlyList<FeedAccountBalanceRow>> GetAccountBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);
}

/// <summary>Phase 4 C11b (E-C11-3): a processed accounting event with its journal and posting exception (gRPC <c>LedgerFeed.GetSourceEvents</c>).</summary>
/// <remarks>Property names match the SQL column aliases of the reader.</remarks>
public sealed class FeedSourceEventRow
{
    public Guid SourceEventId { get; init; }
    public string EventCode { get; init; } = string.Empty;
    public string SourceModule { get; init; } = string.Empty;
    public string SourceDocumentType { get; init; } = string.Empty;
    public string SourceDocumentId { get; init; } = string.Empty;
    public DateOnly DocumentDate { get; init; }
    public string Outcome { get; init; } = string.Empty;
    public Guid? JournalId { get; init; }
    public string? JournalNumber { get; init; }
    public bool JournalReversed { get; init; }
    public Guid? ExceptionId { get; init; }
    public string? ExceptionStatus { get; init; }
    public string? ExceptionReason { get; init; }
}

/// <summary>Phase 4 C11b: one posted automatic journal of a document and event code that has more than one.</summary>
public sealed class FeedDuplicateJournalRow
{
    public string SourceModule { get; init; } = string.Empty;
    public string SourceDocumentType { get; init; } = string.Empty;
    public string SourceDocumentId { get; init; } = string.Empty;
    public string EventCode { get; init; } = string.Empty;
    public Guid JournalId { get; init; }
    public string JournalNumber { get; init; } = string.Empty;
}

/// <summary>Phase 4 C11b: current totals of one account (gRPC <c>LedgerFeed.GetAccountBalances</c>).</summary>
public sealed class FeedAccountBalanceRow
{
    public Guid LedgerAccountId { get; init; }
    public decimal DebitTotal { get; init; }
    public decimal CreditTotal { get; init; }
}

/// <summary>Ledger head of a company (gRPC <c>LedgerFeed.GetHead</c>).</summary>
public sealed class FeedHeadRow
{
    public long EntryCount { get; init; }
    public DateTimeOffset? LastPostedAt { get; init; }
}
