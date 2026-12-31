using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.Party.Domain.Kyc;

/// <summary>
/// A KYC document type (seeded, PartyMaster.md §1.5): the number pattern is checked by the application; types with
/// <see cref="StoreFullNumber"/> false (Aadhaar) keep only the last four characters.
/// </summary>
public sealed class KycDocumentType : AuditableAggregateRoot<Guid>
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const int PatternMaxLength = 200;

    private KycDocumentType()
    {
    }

    public KycDocumentType(Guid id, string code, string name, string numberPattern, bool storeFullNumber)
    {
        Id = id;
        Code = code;
        Name = name;
        NumberPattern = numberPattern;
        StoreFullNumber = storeFullNumber;
        Active = true;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string NumberPattern { get; private set; } = string.Empty;

    public bool StoreFullNumber { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Seeder upsert: name, pattern and storage rule follow the seed file.</summary>
    public void UpdateFromSeed(string name, string numberPattern, bool storeFullNumber)
    {
        Name = name;
        NumberPattern = numberPattern;
        StoreFullNumber = storeFullNumber;
    }

    /// <summary>Whether <paramref name="number"/> (normalised) matches the type's pattern.</summary>
    public bool Accepts(string number) => Regex.IsMatch(number, NumberPattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>The value to store: the full number, or its last four characters.</summary>
    public string StoredValue(string number) => StoreFullNumber || number.Length <= 4 ? number : number[^4..];
}

/// <summary>
/// One KYC record of a party (PartyMaster.md §1.5). History is kept: a replacement makes the old record inactive; nothing is
/// deleted (trigger <c>party_kyc_guard</c>). The number is sensitive and never logged.
/// </summary>
public sealed class PartyKyc : AuditableAggregateRoot<Guid>
{
    public const int NumberMaxLength = 50;

    private PartyKyc()
    {
    }

    public Guid PartyId { get; private set; }

    public Guid KycTypeId { get; private set; }

    public string Number { get; private set; } = string.Empty;

    public Guid? DocumentId { get; private set; }

    public string? VerifiedBy { get; private set; }

    public DateTimeOffset? VerifiedAt { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public bool IsVerified => VerifiedAt is not null;

    public static PartyKyc Create(Guid partyId, KycDocumentType type, string number, Guid? documentId)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new PartyKyc
        {
            Id = Guid.CreateVersion7(), PartyId = partyId, KycTypeId = type.Id, Number = type.StoredValue(number), DocumentId = documentId, Active = true,
        };
    }

    public void Retire()
    {
        Active = false;
    }

    public void Verify(string userId, DateTimeOffset at)
    {
        if (!Active || VerifiedAt is not null)
        {
            throw new DomainException("party.kyc_state", Active ? "The KYC record is already verified." : "A replaced KYC record cannot be verified.");
        }

        VerifiedBy = userId;
        VerifiedAt = at;
    }
}
