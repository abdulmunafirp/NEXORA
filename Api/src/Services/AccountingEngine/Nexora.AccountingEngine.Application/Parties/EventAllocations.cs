using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>One allocation an accounting event asks for: settle <paramref name="Amount"/> against the open item(s) with this document reference.</summary>
/// <param name="DocumentRef">Document reference of the open item to settle.</param>
/// <param name="Amount">Positive amount.</param>
public sealed record EventAllocationInput(string DocumentRef, decimal Amount);

/// <summary>
/// Allocations by document ref of an Auto journal (SupplierPayments.md §1.5, C6 Z4), applied in the posting transaction right
/// after the journal's open items were written: each reference is resolved to the open items of the event's party and control
/// account on the opposite side (oldest due first), those are locked in id order, and the amount is paired with the journal's
/// new open items in line order, split across them. <c>exact</c>: a missing or short target fails the posting; otherwise the
/// amount is applied as far as the target is open. The rest of the journal's open items stays open (advance / credit note).
/// Allocations use source <see cref="AllocationSources.Voucher"/> with the Auto journal ("applied when this journal posted").
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class EventAllocations(AllocationRules rules, IAuditPublisher audit)
{
    /// <summary>Applies <paramref name="requests"/> to the journal's new open items (<paramref name="created"/>).</summary>
    /// <param name="journal">The Auto journal being posted.</param>
    /// <param name="created">The open items the posting just created.</param>
    /// <param name="requests">The event's allocations by document ref.</param>
    /// <param name="exact">True: every allocation in full (posting exception otherwise); false: up to the open amount.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="ConflictException"><c>allocation.target_missing</c> / <c>allocation.exceeds_open</c> (exact only).</exception>
    public async Task ApplyAsync(Journal journal, IReadOnlyList<OpenItem> created, IReadOnlyList<EventAllocationInput> requests, bool exact, CancellationToken cancellationToken)
    {
        var wanted = requests.Where(r => r.Amount > 0 && !string.IsNullOrWhiteSpace(r.DocumentRef)).ToList();
        if (wanted.Count == 0)
        {
            return;
        }

        var sources = created.Where(c => !c.IsReversed).ToList();
        if (sources.Count == 0)
        {
            Fail(exact, AllocationErrors.TargetMissing, "The event has no party line that can settle an open item.");
            return;
        }

        // The event's party lines share one party and control account (one party per accounting event).
        var party = sources[0].PartyId;
        var account = sources[0].LedgerAccountId;
        var side = sources[0].Side;
        var opposite = side == OpenItemSides.Debit ? OpenItemSides.Credit : OpenItemSides.Debit;
        sources = sources.Where(s => s.PartyId == party && s.LedgerAccountId == account && s.Side == side).ToList();

        var targetsByRef = new Dictionary<string, IReadOnlyList<Guid>>(StringComparer.Ordinal);
        foreach (var reference in wanted.Select(w => w.DocumentRef.Trim()).Distinct(StringComparer.Ordinal))
        {
            targetsByRef[reference] = await rules.Repository.OpenItemIdsByRefAsync(journal.OrganizationId, party, account, opposite, reference, cancellationToken);
        }

        var targetIds = targetsByRef.Values.SelectMany(t => t).Distinct().ToList();
        var lookup = targetIds.Count == 0 ? new Dictionary<Guid, OpenItem>() : new Dictionary<Guid, OpenItem>(await rules.LockAsync(journal.OrganizationId, targetIds, cancellationToken));
        sources.ForEach(s => lookup[s.Id] = s);

        var applied = new List<Allocation>();
        foreach (var request in wanted)
        {
            var reference = request.DocumentRef.Trim();
            var targets = targetsByRef[reference].Select(id => lookup[id]).ToList();
            if (targets.Count == 0)
            {
                Fail(exact, AllocationErrors.TargetMissing, $"No open item {reference} of this party can be settled.");
                continue;
            }

            var need = request.Amount;
            foreach (var target in targets)
            {
                foreach (var source in sources)
                {
                    var amount = Math.Min(need, Math.Min(target.OpenAmount, source.OpenAmount));
                    if (amount <= 0)
                    {
                        continue;
                    }

                    var pair = source.Side == OpenItemSides.Debit ? new AllocationPairInput(source.Id, target.Id, amount) : new AllocationPairInput(target.Id, source.Id, amount);
                    applied.AddRange(rules.Apply(party, [pair], lookup, AllocationSources.Voucher, journal.Id));
                    need -= amount;
                }
            }

            if (need > 0)
            {
                Fail(exact, AllocationErrors.ExceedsOpen,
                    $"{request.Amount} cannot be settled against {reference}: {request.Amount - need} was open (or left on this event's party lines).");
            }
        }

        applied.ForEach(rules.Repository.Add);
        if (applied.Count > 0)
        {
            await audit.RecordAsync(AllocationRules.Audit("accounts.allocation.created", "Journal", journal.Id,
                $"{applied.Count} allocation(s) applied by document ref when {journal.Number} posted.", AllocationRules.Pairs(applied)), cancellationToken);
        }
    }

    /// <summary>
    /// Settles the journal's own debit and credit party items against each other (C9, E-C9-3: an invoice paid in the same journal), per party
    /// and control account in line order, and returns the items still open. Source <see cref="AllocationSources.Voucher"/> with the Auto journal.
    /// </summary>
    /// <param name="journal">The Auto journal being posted.</param>
    /// <param name="created">The open items the posting just created.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<OpenItem>> SettleOwnAsync(Journal journal, IReadOnlyList<OpenItem> created, CancellationToken cancellationToken)
    {
        var items = created.Where(c => !c.IsReversed && c.OpenAmount > 0).ToList();
        var applied = new List<Allocation>();
        foreach (var group in items.GroupBy(i => (i.PartyId, i.LedgerAccountId)))
        {
            var lookup = group.ToDictionary(i => i.Id);
            foreach (var debit in group.Where(i => i.Side == OpenItemSides.Debit))
            {
                foreach (var credit in group.Where(i => i.Side == OpenItemSides.Credit))
                {
                    var amount = Math.Min(debit.OpenAmount, credit.OpenAmount);
                    if (amount > 0)
                    {
                        applied.AddRange(rules.Apply(group.Key.PartyId, [new AllocationPairInput(debit.Id, credit.Id, amount)], lookup, AllocationSources.Voucher, journal.Id));
                    }
                }
            }
        }

        applied.ForEach(rules.Repository.Add);
        if (applied.Count > 0)
        {
            await audit.RecordAsync(AllocationRules.Audit("accounts.allocation.created", "Journal", journal.Id,
                $"{applied.Count} allocation(s) settled within {journal.Number} when it posted.", AllocationRules.Pairs(applied)), cancellationToken);
        }

        return items.Where(i => i.OpenAmount > 0).ToList();
    }

    private static void Fail(bool exact, string code, string message)
    {
        if (exact)
        {
            throw new ConflictException(code, message);
        }
    }
}
