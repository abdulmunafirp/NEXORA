using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Posting;

/// <summary>
/// Writes the open items of a posted journal in the posting transaction (ReceivablesPayables.md §1.3): one per party
/// line, kind by account kind, side and journal type. Reversals create none; instead the reversed journal's open items
/// become <c>Reversed</c>.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OpenItemWriter(IPartyRepository parties, IOpenItemRepository openItems)
{
    /// <summary>
    /// Creates the open items of the posted journal and returns them (the voucher's proposals are applied to them next).
    /// <paramref name="partyItemKind"/> (C6b, accounting events only): the kind of the non-invoice-side party items, e.g. <c>CreditNote</c>.
    /// </summary>
    public async Task<IReadOnlyList<OpenItem>> WriteAsync(Journal journal, IReadOnlyDictionary<Guid, AccountFacts> facts, string by, DateTimeOffset at, CancellationToken cancellationToken,
        string? partyItemKind = null)
    {
        var partyLines = journal.JournalType == JournalTypes.Reversal || journal.Number is null ? [] : journal.Lines.Where(l => l.PartyId is not null).ToList();
        if (partyLines.Count == 0)
        {
            return [];
        }

        var lookup = await parties.GetManyAsync(journal.OrganizationId, partyLines.Select(l => l.PartyId!.Value).Distinct().ToList(), cancellationToken);
        var created = partyLines.Select(line => OpenItem.Create(Source(journal, line, facts.GetValueOrDefault(line.LedgerAccountId)?.ControlKind, lookup[line.PartyId!.Value], partyItemKind), by, at))
            .ToList();
        created.ForEach(openItems.Add);
        return created;
    }

    /// <summary>The reversed journal's open items are no longer open (refused while allocations are active).</summary>
    public async Task MarkReversedAsync(Guid journalId, CancellationToken cancellationToken)
    {
        var items = await openItems.ListForJournalAsync(journalId, cancellationToken);
        if (items.Any(i => i.OpenAmount != i.OriginalAmount))
        {
            throw new ConflictException(AllocationErrors.JournalAllocated, "The journal has allocated open items; reverse those allocations first.");
        }

        foreach (var item in items)
        {
            item.MarkReversed();
        }
    }

    private static OpenItemSource Source(Journal journal, JournalLine line, string? controlKind, Party party, string? partyItemKind)
    {
        var debit = line.BaseDebit > 0;
        var kind = Kind(journal.JournalType, controlKind, debit, partyItemKind);
        var documentDate = line.DocumentDate ?? journal.JournalDate;
        var dueDate = line.DueDate ?? (kind is OpenItemKinds.Invoice or OpenItemKinds.Opening ? documentDate.AddDays(party.CreditDays) : documentDate);
        return new OpenItemSource(journal.OrganizationId, line.OrganizationUnitId, party.Id, line.LedgerAccountId, journal.Id, line.Id, journal.Number!, kind,
            debit ? OpenItemSides.Debit : OpenItemSides.Credit, line.DocumentRef, documentDate, dueDate, debit ? line.BaseDebit : line.BaseCredit);
    }

    /// <summary>
    /// Customer debit / supplier credit = invoice; the opposite side = credit note, or an advance when it comes from a
    /// receipt (customer) / payment (supplier); every party line of an opening journal = opening.
    /// </summary>
    internal static string Kind(string journalType, string? controlKind, bool debit, string? partyItemKind = null)
    {
        if (journalType == JournalTypes.Opening)
        {
            return OpenItemKinds.Opening;
        }

        var invoiceSide = controlKind == ControlKinds.Receivable ? debit : !debit;
        if (invoiceSide)
        {
            return OpenItemKinds.Invoice;
        }

        // An accounting event may name the kind of its non-invoice-side items (C6b: a debit note is a CreditNote, not an advance).
        if (journalType == JournalTypes.Auto && partyItemKind is OpenItemKinds.CreditNote or OpenItemKinds.Advance)
        {
            return partyItemKind;
        }

        // Receipts, payments and automatic postings (advance events) on the non-invoice side are advances.
        return journalType is JournalTypes.Receipt or JournalTypes.Payment or JournalTypes.Auto ? OpenItemKinds.Advance : OpenItemKinds.CreditNote;
    }
}
