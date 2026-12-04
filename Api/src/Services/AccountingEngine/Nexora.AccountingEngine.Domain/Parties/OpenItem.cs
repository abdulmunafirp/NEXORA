using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Parties;

/// <summary>Open-item kinds (ReceivablesPayables.md §1.3).</summary>
public static class OpenItemKinds
{
    public const string Invoice = "Invoice";
    public const string CreditNote = "CreditNote";
    public const string Advance = "Advance";
    public const string Opening = "Opening";
}

/// <summary>Open-item statuses.</summary>
public static class OpenItemStatuses
{
    public const string Open = "Open";
    public const string PartlyAllocated = "PartlyAllocated";
    public const string Settled = "Settled";
    public const string Reversed = "Reversed";
}

/// <summary>Sides of an open item: the side of the party line.</summary>
public static class OpenItemSides
{
    public const string Debit = "Dr";
    public const string Credit = "Cr";
}

/// <summary>The posted facts an open item is created from (one party line of a posted journal).</summary>
public sealed record OpenItemSource(
    Guid OrganizationId,
    Guid OrganizationUnitId,
    Guid PartyId,
    Guid LedgerAccountId,
    Guid JournalId,
    Guid JournalLineId,
    string JournalNumber,
    string Kind,
    string Side,
    string? DocumentRef,
    DateOnly DocumentDate,
    DateOnly DueDate,
    decimal Amount);

/// <summary>
/// One posted party amount still waiting to be settled (P2B-Q4, P2B-Q5). Written in the posting transaction; afterwards
/// only allocations (C5) and the reversal of the source journal change <see cref="OpenAmount"/> and <see cref="Status"/>
/// (enforced by the <c>open_items_guard</c> trigger).
/// </summary>
public sealed class OpenItem : IUnitScoped
{
    private OpenItem()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public Guid LedgerAccountId { get; private set; }

    public Guid JournalId { get; private set; }

    public Guid JournalLineId { get; private set; }

    public string JournalNumber { get; private set; } = string.Empty;

    public string Kind { get; private set; } = string.Empty;

    public string Side { get; private set; } = string.Empty;

    public string? DocumentRef { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public decimal OriginalAmount { get; private set; }

    public decimal OpenAmount { get; private set; }

    public string Status { get; private set; } = OpenItemStatuses.Open;

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public uint RowVersion { get; private set; }

    /// <summary>
    /// Starts at 1 and grows with every change of the open amount or status (Phase 3, ReportingProjections.md §1.2): the
    /// ordering key of <c>OpenItemChangedV1</c>, so the Reporting service keeps the newest state whatever the delivery order.
    /// The <c>open_items_guard</c> trigger refuses a change that does not increase it.
    /// </summary>
    public int ChangeVersion { get; private set; } = 1;

    /// <summary>Signed open amount: debit positive, credit negative.</summary>
    public decimal SignedOpenAmount => Side == OpenItemSides.Debit ? OpenAmount : -OpenAmount;

    public static OpenItem Create(OpenItemSource source, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Amount <= 0)
        {
            throw new DomainException("open_item.amount_invalid", "An open item needs an amount greater than zero.");
        }

        return new OpenItem
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = source.OrganizationId,
            OrganizationUnitId = source.OrganizationUnitId,
            PartyId = source.PartyId,
            LedgerAccountId = source.LedgerAccountId,
            JournalId = source.JournalId,
            JournalLineId = source.JournalLineId,
            JournalNumber = source.JournalNumber,
            Kind = source.Kind,
            Side = source.Side,
            DocumentRef = source.DocumentRef,
            DocumentDate = source.DocumentDate,
            DueDate = source.DueDate < source.DocumentDate ? source.DocumentDate : source.DueDate,
            OriginalAmount = source.Amount,
            OpenAmount = source.Amount,
            Status = OpenItemStatuses.Open,
            CreatedAt = at,
            CreatedBy = by,
        };
    }

    public bool IsReversed => Status == OpenItemStatuses.Reversed;

    /// <summary>An allocation settles <paramref name="amount"/> of this item (0 &lt; amount ≤ open amount).</summary>
    public void Allocate(decimal amount)
    {
        if (IsReversed || amount <= 0 || amount > OpenAmount)
        {
            throw new DomainException("allocation.exceeds_open", $"Open item {JournalNumber} has {OpenAmount} open; {amount} cannot be allocated.");
        }

        OpenAmount -= amount;
        Status = StatusFor(OpenAmount);
        ChangeVersion++;
    }

    /// <summary>A reversed allocation gives <paramref name="amount"/> back to this item.</summary>
    public void Release(decimal amount)
    {
        if (IsReversed || amount <= 0 || OpenAmount + amount > OriginalAmount)
        {
            throw new DomainException("allocation.release_invalid", $"Open item {JournalNumber} cannot take back {amount}.");
        }

        OpenAmount += amount;
        Status = StatusFor(OpenAmount);
        ChangeVersion++;
    }

    private string StatusFor(decimal open) => open == 0 ? OpenItemStatuses.Settled : open == OriginalAmount ? OpenItemStatuses.Open : OpenItemStatuses.PartlyAllocated;

    /// <summary>The source journal was reversed: nothing is open any more (allowed only without active allocations).</summary>
    public void MarkReversed()
    {
        if (OpenAmount != OriginalAmount)
        {
            throw new DomainException("journal.allocated", "The journal has allocated open items; reverse the allocations first.");
        }

        OpenAmount = 0;
        Status = OpenItemStatuses.Reversed;
        ChangeVersion++;
    }
}
