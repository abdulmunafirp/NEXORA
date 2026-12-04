using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.Reporting.Application.Ledger;

/// <summary>One GL row as the projection stores it (from an event or the Engine feed); the journal class is already decided.</summary>
public sealed record LedgerRow(
    Guid GlEntryId, Guid UnitId, Guid LedgerAccountId, Guid PeriodId, Guid YearId, Guid JournalId, string JournalNumber, string JournalType,
    string JournalClass, DateOnly PostingDate, int LineNo, Guid HeaderUnitId, Guid? PartyId, string? DocumentRef, string Description,
    decimal Debit, decimal Credit, Guid? ReversalOfJournalId, string SourceModule, string? SourceDocumentType, string? SourceDocumentId,
    DateTimeOffset PostedAt, Guid? PostedByUserId, string? Narration = null, string? VoucherMode = null, Guid? BankAccountId = null,
    Guid? CounterBankAccountId = null, string? InstrumentNo = null, DateOnly? InstrumentDate = null, string? Payee = null, Guid? HeaderPartyId = null);

/// <summary>
/// C5 (E-C5-1): an allocation as the projection stores it – dates are UTC calendar dates (Z4), so a live row and a row
/// rebuilt from the feed are identical; version 1 active, 2 reversed (the highest version wins).
/// </summary>
public sealed record AllocationRow(
    Guid Id, Guid PartyId, Guid DebitOpenItemId, Guid CreditOpenItemId, decimal Amount, string Source, Guid? JournalId, DateOnly AllocatedOn, DateOnly? ReversedOn,
    int Version)
{
    public static AllocationRow From(AllocationChangedV1 e) => new(e.AllocationId, e.PartyId, e.DebitOpenItemId, e.CreditOpenItemId, e.Amount, e.Source, e.JournalId,
        DateOnly.FromDateTime(e.AllocatedAt.UtcDateTime), e.ReversedAt is { } r ? DateOnly.FromDateTime(r.UtcDateTime) : null, e.Version);
}

/// <summary>An open item as the projection stores it (from an event or the Engine feed).</summary>
public sealed record OpenItemRow(
    Guid Id, Guid UnitId, Guid PartyId, Guid LedgerAccountId, Guid JournalId, string JournalNumber, string Kind, string Side, string? DocumentRef,
    DateOnly DocumentDate, DateOnly DueDate, decimal OriginalAmount, decimal OpenAmount, string Status, int Version)
{
    public static OpenItemRow From(OpenItemChangedV1 e) => new(e.OpenItemId, e.UnitId, e.PartyId, e.LedgerAccountId, e.JournalId, e.JournalNumber, e.Kind, e.Side,
        e.DocumentRef, e.DocumentDate, e.DueDate, e.OriginalAmount, e.OpenAmount, e.Status, e.Version);
}

/// <summary>
/// Writes of the ledger consumers (C2 plan §2). Every write runs in a transaction that holds the company's **shared**
/// advisory lock, so consumers run in parallel while the rebuild swap (exclusive lock) waits for them and they wait for it.
/// </summary>
public interface ILedgerProjectionWriter
{
    /// <summary>Starts the transaction and takes the shared per-company lock.</summary>
    Task<ILedgerWriteScope> BeginAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>An open ledger write transaction; the caller's unit of work saves inside it, then <see cref="CommitAsync"/>.</summary>
public interface ILedgerWriteScope : IAsyncDisposable
{
    /// <summary>
    /// Inserts the rows not stored yet (<c>ON CONFLICT (gl_entry_id) DO NOTHING</c>) and, in the same statement, adds only
    /// the inserted rows to <c>period_balances</c> (keys in sorted order) and to the company counters. Returns the number
    /// of rows inserted (0 for a duplicate).
    /// </summary>
    Task<int> InsertLinesAsync(Guid organizationId, IReadOnlyList<LedgerRow> rows, DateTimeOffset occurredAt, CancellationToken cancellationToken);

    /// <summary>Stores the open item unless a state with an equal or higher version is already stored. Returns true when applied.</summary>
    Task<bool> UpsertOpenItemAsync(Guid organizationId, OpenItemRow row, CancellationToken cancellationToken);

    /// <summary>C5: stores the allocation unless a state with an equal or higher version is already stored. Returns true when applied.</summary>
    Task<bool> UpsertAllocationAsync(Guid organizationId, AllocationRow row, CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);
}
