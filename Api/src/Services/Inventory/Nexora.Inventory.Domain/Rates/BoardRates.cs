using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Rates;

/// <summary>Error codes of board rates and rate locks (BoardRates.md).</summary>
public static class RateErrors
{
    public const string Invalid = "rate.invalid";
    public const string PurityInvalid = "rate.purity_invalid";
    public const string EffectiveInvalid = "rate.effective_invalid";
    public const string Missing = "rate.missing";
    public const string LockTimeInvalid = "rate.lock_time_invalid";
    public const string EntryInvalid = "rate.entry_invalid";
}

public static class RateSources
{
    public const string Manual = "Manual";
    public const string Derived = "Derived";
}

public static class RateStatuses
{
    public const string PendingApproval = "PendingApproval";
    public const string Active = "Active";
    public const string Rejected = "Rejected";
}

/// <summary>The derivation of a purity's rate from the basis rate (BoardRates.md §1.1 step 2).</summary>
public static class RateDerivation
{
    /// <summary>
    /// basis × purity % / basis purity %, rounded to the nearest multiple of <paramref name="step"/> (away from zero), then to
    /// 4 decimals: 14,462 × 91.6 / 99.9 = 13,260.45 → 13,260 with step 1.
    /// </summary>
    public static decimal Derive(decimal basisRate, decimal basisPercent, decimal purityPercent, decimal step)
    {
        if (basisPercent <= 0 || step <= 0)
        {
            throw new DomainException(RateErrors.Invalid, "The basis purity and the rounding step must be more than 0.");
        }

        var exact = basisRate * purityPercent / basisPercent;
        return decimal.Round(decimal.Round(exact / step, 0, MidpointRounding.AwayFromZero) * step, 4, MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// A board rate per gram of one purity for one business day (BoardRates.md §1.1). Append-only: only a pending row's status
/// changes once (trigger <c>board_rates_guard</c>). Rows entered together share <see cref="EntryId"/>.
/// </summary>
public sealed class BoardRate : AuditableAggregateRoot<Guid>
{
    public const int NoteMaxLength = 300;

    private BoardRate()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid MetalId { get; private set; }

    public Guid PurityId { get; private set; }

    public decimal RatePerGram { get; private set; }

    public DateOnly RateDate { get; private set; }

    public DateTimeOffset EffectiveAt { get; private set; }

    public string Source { get; private set; } = RateSources.Manual;

    public Guid? BasisRateId { get; private set; }

    public Guid EntryId { get; private set; }

    public string Status { get; private set; } = RateStatuses.Active;

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? Note { get; private set; }

    public static BoardRate Entered(Guid organizationId, Guid metalId, Guid purityId, decimal ratePerGram, DateOnly rateDate, DateTimeOffset effectiveAt,
        Guid entryId, bool pending, string? note)
    {
        if (ratePerGram <= 0 || decimal.Round(ratePerGram, 4) != ratePerGram)
        {
            throw new DomainException(RateErrors.Invalid, "A rate per gram is more than 0 with up to 4 decimals.");
        }

        return new BoardRate
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            MetalId = metalId,
            PurityId = purityId,
            RatePerGram = ratePerGram,
            RateDate = rateDate,
            EffectiveAt = effectiveAt,
            Source = RateSources.Manual,
            EntryId = entryId,
            Status = pending ? RateStatuses.PendingApproval : RateStatuses.Active,
            Note = CleanNote(note),
        };
    }

    public BoardRate DeriveFor(Guid purityId, decimal ratePerGram) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = OrganizationId,
        MetalId = MetalId,
        PurityId = purityId,
        RatePerGram = ratePerGram,
        RateDate = RateDate,
        EffectiveAt = EffectiveAt,
        Source = RateSources.Derived,
        BasisRateId = Id,
        EntryId = EntryId,
        Status = Status,
        Note = Note,
    };

    public void AttachSubmission(Guid submissionId) => ApprovalSubmissionId = submissionId;

    /// <summary>Approval answer (Workflow): pending → Active / Rejected; any other state is left as it is (idempotent).</summary>
    public bool Decide(bool approved, string? by, DateTimeOffset at)
    {
        if (Status != RateStatuses.PendingApproval)
        {
            return false;
        }

        Status = approved ? RateStatuses.Active : RateStatuses.Rejected;
        ApprovedBy = approved ? by : null;
        ApprovedAt = approved ? at : null;
        return true;
    }

    private static string? CleanNote(string? note)
    {
        var text = note?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= NoteMaxLength ? text : throw new DomainException(RateErrors.Invalid, $"The note has at most {NoteMaxLength} characters.");
    }
}

/// <summary>A rate locked for a document (BoardRates.md §1.2). Immutable (trigger <c>rate_locks_guard</c>).</summary>
public sealed class RateLock : AuditableAggregateRoot<Guid>
{
    public const int OwnerTypeMaxLength = 50;

    private RateLock()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid MetalId { get; private set; }

    public Guid PurityId { get; private set; }

    public Guid BoardRateId { get; private set; }

    public decimal RatePerGram { get; private set; }

    public DateTimeOffset LockedAt { get; private set; }

    public string OwnerType { get; private set; } = string.Empty;

    public Guid OwnerId { get; private set; }

    public static RateLock Take(BoardRate rate, DateTimeOffset at, string ownerType, Guid ownerId)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var type = ownerType?.Trim() ?? string.Empty;
        if (type.Length is 0 or > OwnerTypeMaxLength || ownerId == Guid.Empty)
        {
            throw new DomainException(RateErrors.EntryInvalid, "A lock needs its owner (type up to 50 characters and id).");
        }

        return new RateLock
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = rate.OrganizationId,
            MetalId = rate.MetalId,
            PurityId = rate.PurityId,
            BoardRateId = rate.Id,
            RatePerGram = rate.RatePerGram,
            LockedAt = at,
            OwnerType = type,
            OwnerId = ownerId,
        };
    }
}
