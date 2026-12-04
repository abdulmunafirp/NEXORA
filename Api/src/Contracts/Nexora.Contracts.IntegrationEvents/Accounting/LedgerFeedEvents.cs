namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>One posted GL row inside <see cref="LedgerEntriesPostedV1"/> (base-currency amounts).</summary>
/// <param name="GlEntryId">The Engine GL row (consumers de-duplicate by it).</param>
/// <param name="LineNo">Journal line number.</param>
/// <param name="UnitId">Branch of the line (the company id for company level).</param>
/// <param name="LedgerAccountId">Ledger account.</param>
/// <param name="PartyId">Party of the line, when any.</param>
/// <param name="DocumentRef">Document reference of the line, when any.</param>
/// <param name="Description">Line description (or the journal narration).</param>
/// <param name="BaseDebit">Debit in the base currency.</param>
/// <param name="BaseCredit">Credit in the base currency.</param>
public sealed record LedgerEntryLine(
    Guid GlEntryId,
    int LineNo,
    Guid UnitId,
    Guid LedgerAccountId,
    Guid? PartyId,
    string? DocumentRef,
    string Description,
    decimal BaseDebit,
    decimal BaseCredit);

/// <summary>
/// Published by the Accounting Engine in the posting transaction for every posted journal of any type
/// (ReportingProjections.md §1.2, P3-Q1): the journal header and its GL rows. Large journals are split into chunks of
/// at most <c>Engine:LedgerFeedChunkSize</c> lines; every chunk is a separate event with the same header.
/// </summary>
/// <param name="JournalId">The posted journal.</param>
/// <param name="JournalNumber">Accounting number.</param>
/// <param name="JournalType">General, Reversal, Receipt, Payment, Contra, Opening, Closing or Auto.</param>
/// <param name="ReversalOfJournalType">For a reversal: the type of the reversed journal (decides its journal class); null otherwise.</param>
/// <param name="ReversalOfJournalId">For a reversal: the reversed journal.</param>
/// <param name="JournalDate">Posting date.</param>
/// <param name="PeriodId">Financial period.</param>
/// <param name="YearId">Financial year.</param>
/// <param name="HeaderUnitId">Header branch (the company id for company level).</param>
/// <param name="SourceModule">Originating module.</param>
/// <param name="SourceDocumentType">Originating document type, when any.</param>
/// <param name="SourceDocumentId">Originating document, when any.</param>
/// <param name="PostedAt">Posting time.</param>
/// <param name="PostedByUserId">Poster; null for system postings.</param>
/// <param name="ChunkIndex">Zero-based chunk number.</param>
/// <param name="ChunkCount">Number of chunks of this journal.</param>
/// <param name="Lines">The GL rows of this chunk.</param>
/// <param name="Narration">Phase 3 C5 (additive, E-C5-2): the journal narration.</param>
/// <param name="VoucherMode">Phase 3 C5: Bank or Cash for Receipt / Payment / Contra vouchers; null otherwise.</param>
/// <param name="BankAccountId">Phase 3 C5: the voucher's bank or cash ledger account.</param>
/// <param name="CounterBankAccountId">Phase 3 C5: the other bank / cash account of a Contra voucher.</param>
/// <param name="InstrumentNo">Phase 3 C5: cheque / transfer reference.</param>
/// <param name="InstrumentDate">Phase 3 C5: instrument date.</param>
/// <param name="Payee">Phase 3 C5: payee of a payment.</param>
/// <param name="PartyId">Phase 3 C5: the voucher's header party.</param>
public sealed record LedgerEntriesPostedV1(
    Guid JournalId,
    string JournalNumber,
    string JournalType,
    string? ReversalOfJournalType,
    Guid? ReversalOfJournalId,
    DateOnly JournalDate,
    Guid PeriodId,
    Guid YearId,
    Guid HeaderUnitId,
    string SourceModule,
    string? SourceDocumentType,
    string? SourceDocumentId,
    DateTimeOffset PostedAt,
    Guid? PostedByUserId,
    int ChunkIndex,
    int ChunkCount,
    IReadOnlyList<LedgerEntryLine> Lines,
    string? Narration = null,
    string? VoucherMode = null,
    Guid? BankAccountId = null,
    Guid? CounterBankAccountId = null,
    string? InstrumentNo = null,
    DateOnly? InstrumentDate = null,
    string? Payee = null,
    Guid? PartyId = null) : IntegrationEvent;

/// <summary>
/// Phase 3 C5 (additive, E-C5-1): published by the Accounting Engine in the transaction that created or reversed an
/// allocation (ReceivablesPayables.md §1.4). Carries the allocation's full state; <paramref name="Version"/> is 1 when
/// created and 2 when reversed, so consumers keep the highest and ignore duplicates and older states.
/// </summary>
/// <param name="AllocationId">The allocation.</param>
/// <param name="PartyId">Party of both open items.</param>
/// <param name="DebitOpenItemId">The debit open item.</param>
/// <param name="CreditOpenItemId">The credit open item.</param>
/// <param name="Amount">Allocated amount.</param>
/// <param name="Source">Manual or Voucher.</param>
/// <param name="JournalId">The voucher that applied it (source Voucher).</param>
/// <param name="AllocatedAt">When the allocation was made (its creation time).</param>
/// <param name="ReversedAt">When it was reversed; null while active.</param>
/// <param name="Version">1 created, 2 reversed.</param>
public sealed record AllocationChangedV1(
    Guid AllocationId,
    Guid PartyId,
    Guid DebitOpenItemId,
    Guid CreditOpenItemId,
    decimal Amount,
    string Source,
    Guid? JournalId,
    DateTimeOffset AllocatedAt,
    DateTimeOffset? ReversedAt,
    int Version) : IntegrationEvent;

/// <summary>
/// Published by the Accounting Engine in the transaction that created or changed an open item (creation at posting,
/// allocation, allocation reversal, journal reversal – ReportingProjections.md §1.2). Carries the item's full state;
/// consumers keep the highest <paramref name="Version"/>, so duplicates and out-of-order delivery are harmless.
/// </summary>
/// <param name="OpenItemId">The open item.</param>
/// <param name="UnitId">Branch.</param>
/// <param name="PartyId">Party.</param>
/// <param name="LedgerAccountId">Control account.</param>
/// <param name="JournalId">Source journal.</param>
/// <param name="JournalNumber">Source journal number.</param>
/// <param name="Kind">Invoice, CreditNote, Advance or Opening.</param>
/// <param name="Side">Dr or Cr.</param>
/// <param name="DocumentRef">Document reference, when any.</param>
/// <param name="DocumentDate">Document date.</param>
/// <param name="DueDate">Due date.</param>
/// <param name="OriginalAmount">Original amount.</param>
/// <param name="OpenAmount">Amount still open.</param>
/// <param name="Status">Open, PartlyAllocated, Settled or Reversed.</param>
/// <param name="Version">The Engine's <c>change_version</c> after the change.</param>
public sealed record OpenItemChangedV1(
    Guid OpenItemId,
    Guid UnitId,
    Guid PartyId,
    Guid LedgerAccountId,
    Guid JournalId,
    string JournalNumber,
    string Kind,
    string Side,
    string? DocumentRef,
    DateOnly DocumentDate,
    DateOnly DueDate,
    decimal OriginalAmount,
    decimal OpenAmount,
    string Status,
    int Version) : IntegrationEvent;
