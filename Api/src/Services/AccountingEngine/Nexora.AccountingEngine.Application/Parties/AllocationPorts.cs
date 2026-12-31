using FluentValidation;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Error codes of allocations (ReceivablesPayables.md §1.4).</summary>
public static class AllocationErrors
{
    public const string ExceedsOpen = "allocation.exceeds_open";
    public const string Mismatch = "allocation.mismatch";
    public const string SidesInvalid = "allocation.sides_invalid";
    public const string ItemUnknown = "allocation.item_unknown";
    public const string ItemReversed = "allocation.item_reversed";
    public const string AlreadyReversed = "allocation.already_reversed";
    public const string TargetMissing = "allocation.target_missing";
    public const string NotAllowed = "allocation.not_allowed";
    public const string OutOfScope = "allocation.out_of_scope";
    public const string JournalAllocated = "journal.allocated";
}

/// <summary>Limits of allocation requests (<c>Allocations:MaxPerRequest</c>).</summary>
public sealed class AllocationOptions
{
    public const string SectionName = "Allocations";

    public int MaxPerRequest { get; set; } = 200;
}

/// <summary>Database transaction of a manual allocation (open items locked until commit).</summary>
public interface IAllocationTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Persistence of allocations and voucher allocation proposals.</summary>
public interface IAllocationRepository
{
    Task<IAllocationTransaction> BeginAsync(CancellationToken cancellationToken);

    /// <summary>Locks the company's open items with these ids (<c>FOR UPDATE</c>, id order, regardless of data scope); returns the ids found.</summary>
    Task<IReadOnlyList<Guid>> LockOpenItemsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The open items the caller may see (data scope applies), tracked.</summary>
    Task<IReadOnlyList<OpenItem>> GetOpenItemsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Open (not settled, not reversed) items of a party and account on one side, oldest due first (then document date, number).</summary>
    Task<IReadOnlyList<OpenItem>> OpenItemsOnSideAsync(Guid organizationId, Guid partyId, Guid? ledgerAccountId, string side, CancellationToken cancellationToken);

    /// <summary>
    /// Ids of the open (not settled, not reversed) items of a party and account on one side with this document reference,
    /// oldest due first (then document date, number), regardless of data scope (C6 allocation by document ref).
    /// </summary>
    Task<IReadOnlyList<Guid>> OpenItemIdsByRefAsync(Guid organizationId, Guid partyId, Guid ledgerAccountId, string side, string documentRef, CancellationToken cancellationToken);

    Task<Allocation?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Allocation>> ListAsync(Guid organizationId, Guid? partyId, Guid? openItemId, CancellationToken cancellationToken);

    void Add(Allocation allocation);

    Task<IReadOnlyList<VoucherAllocation>> ProposalsAsync(Guid journalId, CancellationToken cancellationToken);

    /// <summary>Replaces the draft voucher's proposals.</summary>
    Task ReplaceProposalsAsync(Guid journalId, IReadOnlyList<VoucherAllocation> proposals, CancellationToken cancellationToken);
}

public sealed record AllocationPairInput(Guid DebitOpenItemId, Guid CreditOpenItemId, decimal Amount);

/// <summary>An open item a draft voucher proposes to settle.</summary>
public sealed record VoucherAllocationInput(Guid OpenItemId, decimal Amount);

public sealed record AllocationDto(
    Guid Id, Guid PartyId, Guid DebitOpenItemId, string DebitJournalNumber, string? DebitDocumentRef, Guid CreditOpenItemId, string CreditJournalNumber, string? CreditDocumentRef,
    decimal Amount, string Source, Guid? JournalId, DateTimeOffset CreatedAt, string? CreatedBy, string? CreatedByName, DateTimeOffset? ReversedAt, string? ReversedBy, string? ReverseReason);

/// <summary>The suggested pairs for one open item (oldest due first until it is used up).</summary>
public sealed record AllocationSuggestionDto(Guid OpenItemId, decimal OpenAmount, IReadOnlyList<AllocationPairInput> Items, decimal Remaining);

/// <summary>Open items a voucher may settle (opposite side) and whether the panel pre-fills the suggestion.</summary>
public sealed record VoucherOpenItemsDto(bool AutoSuggest, IReadOnlyList<OpenItemDto> Items);

public sealed record VoucherProposalDto(Guid OpenItemId, decimal Amount);

public sealed record CreateAllocations(Guid PartyId, IReadOnlyList<AllocationPairInput> Items);

public sealed record ReverseAllocation(Guid Id, string Reason);

public sealed record SuggestAllocations(Guid PartyId, Guid OpenItemId);

public sealed record ListAllocations(Guid? PartyId, Guid? OpenItemId);

public sealed class CreateAllocationsValidator : AbstractValidator<CreateAllocations>
{
    /// <summary>The configured maximum per request is checked by the handler (<see cref="AllocationOptions"/>).</summary>
    public CreateAllocationsValidator()
    {
        RuleFor(c => c.PartyId).NotEmpty();
        RuleFor(c => c.Items).NotNull().Must(i => i.Count is > 0).WithMessage("Give at least one allocation.");
        RuleForEach(c => c.Items).ChildRules(pair =>
        {
            pair.RuleFor(p => p.Amount).GreaterThan(0).WithErrorCode("allocation.amount_invalid").LessThanOrEqualTo(999_999_999_999_999m);
            pair.RuleFor(p => p.CreditOpenItemId).NotEqual(p => p.DebitOpenItemId).WithErrorCode(AllocationErrors.SidesInvalid).WithMessage("Choose two different open items.");
        });
    }
}

public sealed class ReverseAllocationValidator : AbstractValidator<ReverseAllocation>
{
    public ReverseAllocationValidator() =>
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length >= 5).WithMessage("Give a reason of at least 5 characters.").MaximumLength(Allocation.ReasonMaxLength);
}
