using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>
/// Checks and application of allocations (ReceivablesPayables.md §1.4): open items are locked in id order, each pair must
/// be one debit and one credit item of the same party and control account, not reversed, with the amount within both
/// open amounts. Never touches GL rows.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AllocationRules(IAllocationRepository repository, IUserNameResolver users)
{
    public IAllocationRepository Repository => repository;

    /// <summary>Locks the items and loads those in the caller's scope: unknown ids → 400, ids outside the scope → 403.</summary>
    public async Task<IReadOnlyDictionary<Guid, OpenItem>> LockAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToList();
        var locked = await repository.LockOpenItemsAsync(organizationId, distinct, cancellationToken);
        if (locked.Count != distinct.Count)
        {
            throw Invalid(AllocationErrors.ItemUnknown, "items", "An open item does not exist in this company.");
        }

        var items = await repository.GetOpenItemsAsync(organizationId, distinct, cancellationToken);
        return items.Count == distinct.Count ? items.ToDictionary(i => i.Id) : throw new DataScopeDeniedException("OpenItem", organizationId, null);
    }

    /// <summary>Applies the pairs in order (each sees the open amounts the earlier ones left).</summary>
    public IReadOnlyList<Allocation> Apply(Guid partyId, IReadOnlyList<AllocationPairInput> pairs, IReadOnlyDictionary<Guid, OpenItem> items, string source, Guid? journalId)
    {
        var result = new List<Allocation>(pairs.Count);
        foreach (var (pair, index) in pairs.Select((p, i) => (p, i)))
        {
            var (debit, credit) = (items[pair.DebitOpenItemId], items[pair.CreditOpenItemId]);
            EnsurePair(partyId, debit, credit, index);
            if (pair.Amount > debit.OpenAmount || pair.Amount > credit.OpenAmount)
            {
                throw new ConflictException(AllocationErrors.ExceedsOpen,
                    $"Allocation {index + 1}: {pair.Amount} exceeds the open amount ({debit.JournalNumber}: {debit.OpenAmount}, {credit.JournalNumber}: {credit.OpenAmount}).");
            }

            result.Add(Allocation.Apply(debit, credit, pair.Amount, source, journalId));
        }

        return result;
    }

    private static void EnsurePair(Guid partyId, OpenItem debit, OpenItem credit, int index)
    {
        if (debit.IsReversed || credit.IsReversed)
        {
            throw new ConflictException(AllocationErrors.ItemReversed, $"Allocation {index + 1}: a reversed open item cannot be allocated.");
        }

        if (debit.Side != OpenItemSides.Debit || credit.Side != OpenItemSides.Credit)
        {
            throw Invalid(AllocationErrors.SidesInvalid, $"items[{index}]", "Each allocation needs one debit and one credit open item.");
        }

        if (debit.PartyId != partyId || credit.PartyId != partyId || debit.LedgerAccountId != credit.LedgerAccountId)
        {
            throw Invalid(AllocationErrors.Mismatch, $"items[{index}]", "Both open items must belong to this party and the same control account.");
        }
    }

    /// <summary>Oldest due first (then document date, number) until <paramref name="item"/> is used up.</summary>
    public async Task<AllocationSuggestionDto> SuggestAsync(OpenItem item, CancellationToken cancellationToken)
    {
        var opposite = item.Side == OpenItemSides.Debit ? OpenItemSides.Credit : OpenItemSides.Debit;
        var candidates = await repository.OpenItemsOnSideAsync(item.OrganizationId, item.PartyId, item.LedgerAccountId, opposite, cancellationToken);
        var remaining = item.IsReversed ? 0 : item.OpenAmount;
        var pairs = new List<AllocationPairInput>();
        foreach (var other in candidates.Where(c => c.Id != item.Id && remaining > 0))
        {
            var amount = Math.Min(remaining, other.OpenAmount);
            pairs.Add(item.Side == OpenItemSides.Debit ? new AllocationPairInput(item.Id, other.Id, amount) : new AllocationPairInput(other.Id, item.Id, amount));
            remaining -= amount;
        }

        return new AllocationSuggestionDto(item.Id, item.OpenAmount, pairs, remaining);
    }

    public async Task<IReadOnlyList<AllocationDto>> ToDtosAsync(Guid organizationId, IReadOnlyList<Allocation> allocations, CancellationToken cancellationToken)
    {
        var itemIds = allocations.SelectMany(a => new[] { a.DebitOpenItemId, a.CreditOpenItemId }).Distinct().ToList();
        var items = (await repository.GetOpenItemsAsync(organizationId, itemIds, cancellationToken)).ToDictionary(i => i.Id);
        var people = await users.ResolveAsync(organizationId, allocations.Select(a => a.CreatedBy ?? string.Empty), cancellationToken);
        return allocations.Select(a => new AllocationDto(a.Id, a.PartyId, a.DebitOpenItemId, items.GetValueOrDefault(a.DebitOpenItemId)?.JournalNumber ?? "—", items.GetValueOrDefault(a.DebitOpenItemId)?.DocumentRef,
            a.CreditOpenItemId, items.GetValueOrDefault(a.CreditOpenItemId)?.JournalNumber ?? "—", items.GetValueOrDefault(a.CreditOpenItemId)?.DocumentRef, a.Amount, a.Source, a.JournalId,
            a.CreatedAt, a.CreatedBy, people.NameOf(a.CreatedBy), a.ReversedAt, a.ReversedBy, a.ReverseReason)).ToList();
    }

    public static AuditEntry Audit(string action, string entityType, Guid entityId, string summary, IReadOnlyDictionary<string, object?> values) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = entityId.ToString(),
        NewValues = values,
    };

    public static Dictionary<string, object?> Pairs(IEnumerable<Allocation> allocations) => new()
    {
        ["allocations"] = allocations.Select(a => new { a.Id, a.DebitOpenItemId, a.CreditOpenItemId, a.Amount, a.Source, a.JournalId }).ToList(),
    };

    public static ValidationException Invalid(string code, string field, string message) => new([new ValidationFailure(field, message) { ErrorCode = code }]);
}

/// <summary>
/// Allocation proposals of draft Receipt / Payment vouchers (ReceivablesPayables.md §1.4 step 4): checked and stored on
/// save, applied in the posting transaction against the voucher's new open items; the rest stays open as the advance.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class VoucherAllocations(AllocationRules rules, IAuditPublisher audit)
{
    /// <summary>Replaces the draft's proposals; each item must be opposite to a party line of the same party and account, within its open amount and the line total.</summary>
    public async Task SaveAsync(Journal journal, IReadOnlyList<VoucherAllocationInput> inputs, CancellationToken cancellationToken)
    {
        if (inputs.Count > 0 && journal.JournalType is not (JournalTypes.Receipt or JournalTypes.Payment))
        {
            throw AllocationRules.Invalid(AllocationErrors.NotAllowed, "allocations", "Only receipt and payment vouchers settle open items.");
        }

        var items = inputs.Count == 0 ? new Dictionary<Guid, OpenItem>() : (await rules.Repository.GetOpenItemsAsync(journal.OrganizationId, inputs.Select(i => i.OpenItemId).Distinct().ToList(), cancellationToken)).ToDictionary(i => i.Id);
        foreach (var (input, index) in inputs.Select((x, i) => (x, i)))
        {
            var item = items.GetValueOrDefault(input.OpenItemId) ?? throw AllocationRules.Invalid(AllocationErrors.ItemUnknown, $"allocations[{index}]", "The open item does not exist.");
            EnsureProposal(journal, item, input.Amount, index);
        }

        EnsureWithinLines(journal, inputs, items);
        await rules.Repository.ReplaceProposalsAsync(journal.Id, inputs.Where(i => i.Amount > 0).Select(i => VoucherAllocation.Create(journal.Id, i.OpenItemId, i.Amount)).ToList(), cancellationToken);
    }

    private static void EnsureProposal(Journal journal, OpenItem item, decimal amount, int index)
    {
        if (TargetLines(journal, item).Count == 0)
        {
            throw AllocationRules.Invalid(AllocationErrors.Mismatch, $"allocations[{index}]", $"Open item {item.JournalNumber} does not belong to a party and account of this voucher's lines (opposite side).");
        }

        if (item.IsReversed || amount <= 0 || amount > item.OpenAmount)
        {
            throw new ConflictException(AllocationErrors.ExceedsOpen, $"Open item {item.JournalNumber} has {item.OpenAmount} open; {amount} cannot be allocated.");
        }
    }

    /// <summary>The voucher's party lines an item can be allocated against: same party and account, opposite side.</summary>
    private static List<JournalLine> TargetLines(Journal journal, OpenItem item) =>
        journal.Lines.Where(l => l.PartyId == item.PartyId && l.LedgerAccountId == item.LedgerAccountId && (item.Side == OpenItemSides.Debit ? l.Credit > 0 : l.Debit > 0)).ToList();

    private static void EnsureWithinLines(Journal journal, IReadOnlyList<VoucherAllocationInput> inputs, IReadOnlyDictionary<Guid, OpenItem> items)
    {
        foreach (var group in inputs.GroupBy(i => (items[i.OpenItemId].PartyId, items[i.OpenItemId].LedgerAccountId)))
        {
            var lineTotal = TargetLines(journal, items[group.First().OpenItemId]).Sum(l => l.Debit + l.Credit);
            if (group.Sum(i => i.Amount) > lineTotal)
            {
                throw AllocationRules.Invalid("allocation.exceeds_line", "allocations", $"The proposed allocations ({group.Sum(i => i.Amount)}) exceed the voucher's party amount ({lineTotal}).");
            }
        }
    }

    /// <summary>In the posting transaction: applies the proposals against the open items the voucher just created (409 when an item no longer has enough open).</summary>
    public async Task ApplyAtPostingAsync(Journal journal, IReadOnlyList<OpenItem> created, CancellationToken cancellationToken)
    {
        var proposals = journal.JournalType is JournalTypes.Receipt or JournalTypes.Payment ? await rules.Repository.ProposalsAsync(journal.Id, cancellationToken) : [];
        if (proposals.Count == 0)
        {
            return;
        }

        var items = await rules.LockAsync(journal.OrganizationId, proposals.Select(p => p.OpenItemId).ToList(), cancellationToken);
        var lookup = new Dictionary<Guid, OpenItem>(items);
        var pairs = proposals.Select(p => (Party: items[p.OpenItemId].PartyId, Pair: PairWithTarget(items[p.OpenItemId], p.Amount, created, lookup))).ToList();
        var applied = pairs.GroupBy(p => p.Party).SelectMany(g => rules.Apply(g.Key, g.Select(x => x.Pair).ToList(), lookup, AllocationSources.Voucher, journal.Id)).ToList();
        applied.ForEach(rules.Repository.Add);
        await audit.RecordAsync(AllocationRules.Audit("accounts.allocation.created", "Journal", journal.Id, $"{applied.Count} allocation(s) applied by voucher {journal.Number}.", AllocationRules.Pairs(applied)), cancellationToken);
    }

    /// <summary>The pair of a proposed item with the voucher's new open item of the same party and account (opposite side).</summary>
    private static AllocationPairInput PairWithTarget(OpenItem item, decimal amount, IReadOnlyList<OpenItem> created, Dictionary<Guid, OpenItem> lookup)
    {
        var target = created.FirstOrDefault(c => c.PartyId == item.PartyId && c.LedgerAccountId == item.LedgerAccountId && c.Side != item.Side)
            ?? throw new ConflictException(AllocationErrors.TargetMissing, $"No party line of this voucher can settle open item {item.JournalNumber}.");
        lookup[target.Id] = target;
        return item.Side == OpenItemSides.Debit ? new AllocationPairInput(item.Id, target.Id, amount) : new AllocationPairInput(target.Id, item.Id, amount);
    }
}
