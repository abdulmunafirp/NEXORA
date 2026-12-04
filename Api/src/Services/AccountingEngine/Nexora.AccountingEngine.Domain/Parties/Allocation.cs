using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Parties;

/// <summary>Where an allocation came from.</summary>
public static class AllocationSources
{
    public const string Manual = "Manual";
    public const string Voucher = "Voucher";
}

/// <summary>
/// Matches a debit open item with a credit open item of the same party and control account (ReceivablesPayables.md §1.4,
/// P2B-Q5). A sub-ledger operation: both sides are already in the GL, so the GL never changes. Never deleted; a reversal
/// gives both amounts back and keeps the row.
/// </summary>
public sealed class Allocation : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int ReasonMaxLength = 500;

    private Allocation()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid PartyId { get; private set; }

    public Guid DebitOpenItemId { get; private set; }

    public Guid CreditOpenItemId { get; private set; }

    public decimal Amount { get; private set; }

    public string Source { get; private set; } = AllocationSources.Manual;

    /// <summary>The voucher that applied it (source Voucher).</summary>
    public Guid? JournalId { get; private set; }

    public DateTimeOffset? ReversedAt { get; private set; }

    public string? ReversedBy { get; private set; }

    public string? ReverseReason { get; private set; }

    public bool IsReversed => ReversedAt is not null;

    /// <summary>Allocates <paramref name="amount"/> between a debit and a credit item of one party and account; lowers both open amounts.</summary>
    public static Allocation Apply(OpenItem debit, OpenItem credit, decimal amount, string source, Guid? journalId)
    {
        ArgumentNullException.ThrowIfNull(debit);
        ArgumentNullException.ThrowIfNull(credit);
        if (debit.Side != OpenItemSides.Debit || credit.Side != OpenItemSides.Credit)
        {
            throw new DomainException("allocation.sides_invalid", "An allocation needs one debit and one credit open item.");
        }

        if (debit.OrganizationId != credit.OrganizationId || debit.PartyId != credit.PartyId || debit.LedgerAccountId != credit.LedgerAccountId)
        {
            throw new DomainException("allocation.mismatch", "Both open items must belong to the same party and control account.");
        }

        debit.Allocate(amount);
        credit.Allocate(amount);
        return new Allocation
        {
            Id = Guid.CreateVersion7(), OrganizationId = debit.OrganizationId, PartyId = debit.PartyId, DebitOpenItemId = debit.Id, CreditOpenItemId = credit.Id,
            Amount = amount, Source = source, JournalId = journalId,
        };
    }

    /// <summary>Gives both amounts back; the row stays with who, when and why.</summary>
    public void Reverse(OpenItem debit, OpenItem credit, string by, DateTimeOffset at, string reason)
    {
        ArgumentNullException.ThrowIfNull(debit);
        ArgumentNullException.ThrowIfNull(credit);
        if (IsReversed)
        {
            throw new DomainException("allocation.already_reversed", "The allocation is already reversed.");
        }

        debit.Release(Amount);
        credit.Release(Amount);
        ReversedAt = at;
        ReversedBy = by;
        ReverseReason = reason.Trim();
    }
}

/// <summary>An open item a draft Receipt / Payment voucher proposes to settle; applied as an allocation at posting.</summary>
public sealed class VoucherAllocation
{
    private VoucherAllocation()
    {
    }

    public Guid Id { get; private set; }

    public Guid JournalId { get; private set; }

    public Guid OpenItemId { get; private set; }

    public decimal Amount { get; private set; }

    public static VoucherAllocation Create(Guid journalId, Guid openItemId, decimal amount) => amount > 0
        ? new VoucherAllocation { Id = Guid.CreateVersion7(), JournalId = journalId, OpenItemId = openItemId, Amount = amount }
        : throw new DomainException("allocation.amount_invalid", "A proposed allocation needs an amount greater than zero.");
}
