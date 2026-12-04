using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Ledger;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.Posting;

/// <summary>Ledger feed for the Reporting service (section <c>LedgerFeed</c>, ReportingProjections.md §1.2).</summary>
public sealed class LedgerFeedOptions
{
    public const string SectionName = "LedgerFeed";

    /// <summary>GL rows per <see cref="LedgerEntriesPostedV1"/> chunk (large journals are split).</summary>
    public int ChunkSize { get; set; } = 500;

    /// <summary>Largest page a <c>LedgerFeed</c> gRPC call returns.</summary>
    public int MaxPageSize { get; set; } = 5000;
}

/// <summary>
/// Builds the <see cref="LedgerEntriesPostedV1"/> chunks of a posted journal: the header once per chunk and the GL rows
/// with the party and document reference of their journal line. Published by <see cref="PostingRoutine"/> in the posting
/// transaction, so the events exist exactly when the GL rows exist.
/// </summary>
public static class LedgerFeedEvents
{
    /// <param name="journal">The posted journal.</param>
    /// <param name="entries">Its GL rows.</param>
    /// <param name="reversalOfJournalType">For a reversal: the reversed journal's type.</param>
    /// <param name="chunkSize">GL rows per event.</param>
    /// <param name="actor">Who posted.</param>
    /// <param name="bankLedgerAccountId">C5: the ledger account of the voucher's bank / cash account.</param>
    /// <param name="counterBankLedgerAccountId">C5: the ledger account of a Contra voucher's other bank / cash account.</param>
    public static IReadOnlyList<LedgerEntriesPostedV1> For(
        Journal journal, IReadOnlyList<GlEntry> entries, string? reversalOfJournalType, int chunkSize, string actor, Guid? bankLedgerAccountId = null, Guid? counterBankLedgerAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(entries);
        var size = Math.Max(chunkSize, 1);
        var lines = journal.Lines.ToDictionary(l => l.Id);
        var rows = entries.OrderBy(e => e.LineNo).Select(e =>
        {
            var line = lines.GetValueOrDefault(e.JournalLineId);
            return new LedgerEntryLine(e.Id, e.LineNo, e.OrganizationUnitId, e.LedgerAccountId, line?.PartyId, line?.DocumentRef, e.Description, e.BaseDebit, e.BaseCredit);
        }).ToList();
        var chunks = rows.Chunk(size).ToList();
        var first = entries.Count > 0 ? entries[0] : null;
        return chunks.Select((chunk, index) => new LedgerEntriesPostedV1(
            journal.Id, journal.Number!, journal.JournalType, reversalOfJournalType, journal.ReversalOfJournalId, journal.JournalDate,
            first?.PeriodId ?? journal.PeriodId!.Value, first?.YearId ?? journal.YearId!.Value, journal.OrganizationUnitId,
            journal.SourceModule, journal.SourceDocumentType, journal.SourceDocumentId, journal.PostedAt ?? first?.CreatedAt ?? DateTimeOffset.UtcNow,
            journal.PostedByUserId, index, chunks.Count, chunk,
            Narration: journal.Narration, VoucherMode: journal.VoucherMode, BankAccountId: bankLedgerAccountId, CounterBankAccountId: counterBankLedgerAccountId,
            InstrumentNo: journal.InstrumentNo, InstrumentDate: journal.InstrumentDate, Payee: journal.Payee, PartyId: journal.PartyId)
        {
            OrganizationId = journal.OrganizationId,
            UserId = actor,
        }).ToList();
    }
}
