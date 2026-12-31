using FluentValidation;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Parties;

/// <summary>Payment terms in a request.</summary>
public sealed record PartyTermsInput(int CreditDays = 0, decimal? CreditLimit = null, string? DefaultPaymentMode = null, decimal? EarlyDiscountPercent = null, int? EarlyDiscountDays = null)
{
    public PartyTermsDetails ToDetails() => new(CreditDays, CreditLimit, string.IsNullOrWhiteSpace(DefaultPaymentMode) ? null : DefaultPaymentMode.Trim(), EarlyDiscountPercent, EarlyDiscountDays);
}

/// <summary>A contact person in a request.</summary>
public sealed record PartyContactInput(string Name, string? Role = null, string? Mobile = null, string? Email = null, bool IsPrimary = false);

/// <summary>
/// A party in a create or update request (PartyMaster.md §1.1–§1.6). <c>Code</c> may be blank when <c>parties.code.mode</c> is
/// <c>Auto</c> (K4). The default accounts are <c>ReceivableAccountId</c> / <c>PayableAccountId</c>; the lists hold every
/// assigned account of the kind (the default is added when missing).
/// </summary>
public sealed record PartyInput(
    string? Code,
    string Name,
    string PartyType,
    string? DisplayName = null,
    string? SupplierType = null,
    string? Category = null,
    string? Email = null,
    string? Mobile = null,
    string? Notes = null,
    string? RegistrationType = null,
    string? Gstin = null,
    string? Pan = null,
    string? StateCode = null,
    string? OtherTaxId = null,
    PartyTermsInput? Terms = null,
    Guid? ReceivableAccountId = null,
    Guid? PayableAccountId = null,
    IReadOnlyList<Guid>? ReceivableAccountIds = null,
    IReadOnlyList<Guid>? PayableAccountIds = null,
    IReadOnlyList<AddressInput>? Addresses = null,
    IReadOnlyList<PartyContactInput>? Contacts = null,
    IReadOnlyList<Guid>? BranchUnitIds = null)
{
    public string EffectiveRegistrationType => string.IsNullOrWhiteSpace(RegistrationType) ? RegistrationTypes.Unregistered : RegistrationType.Trim();

    public PartyDetails ToDetails(string code) =>
        new(code, Name.Trim(), DisplayName, PartyType, SupplierType, Category, Email, Mobile, Notes, EffectiveRegistrationType, Gstin, Pan, StateCode, OtherTaxId,
            (Terms ?? new PartyTermsInput()).ToDetails(), ReceivableAccountId, PayableAccountId, ReceivableAccountIds, PayableAccountIds,
            (Contacts ?? []).Select(c => new PartyContactDetails(c.Name, c.Role, c.Mobile, c.Email, c.IsPrimary)).ToList(), BranchUnitIds);
}

/// <summary>Party codes follow the Phase 2A code rules.</summary>
public static partial class PartyCodes
{
    public static bool IsValid(string code) => CodePattern().IsMatch(code);

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9._-]{1,30}$")]
    private static partial System.Text.RegularExpressions.Regex CodePattern();
}

/// <summary>Field rules of a party request; the domain re-checks type, tax details, terms and accounts.</summary>
public sealed class PartyInputValidator : AbstractValidator<PartyInput>
{
    public PartyInputValidator()
    {
        RuleFor(p => p.Code).Must(c => PartyCodes.IsValid(c!.Trim())).When(p => !string.IsNullOrWhiteSpace(p.Code))
            .WithErrorCode(PartyErrors.CodeInvalid).WithMessage("Code must be 1-30 letters, digits, '.', '-' or '_'.");
        RuleFor(p => p.Name).NotEmpty().MaximumLength(PartyEntity.NameMaxLength);
        RuleFor(p => p.DisplayName).MaximumLength(PartyEntity.NameMaxLength);
        RuleFor(p => p.PartyType).Must(t => PartyTypes.All.Contains(t)).WithErrorCode(PartyDomainErrors.TypeInvalid)
            .WithMessage($"Party type must be one of {string.Join(", ", PartyTypes.All)}.");
        RuleFor(p => p.SupplierType).Must(t => t is null || SupplierTypes.All.Contains(t)).WithErrorCode(PartyDomainErrors.SupplierTypeInvalid)
            .WithMessage($"Supplier type must be one of {string.Join(", ", SupplierTypes.All)}.");
        RuleFor(p => p.Category).MaximumLength(PartyEntity.CategoryMaxLength);
        RuleFor(p => p.Email).MaximumLength(PartyEntity.EmailMaxLength).EmailAddress().When(p => !string.IsNullOrWhiteSpace(p.Email));
        RuleFor(p => p.Mobile).MaximumLength(PartyEntity.MobileMaxLength).Matches("^[0-9+ ]*$").When(p => !string.IsNullOrWhiteSpace(p.Mobile))
            .WithMessage("Mobile may contain digits, '+' and spaces (max 20).");
        RuleFor(p => p.Notes).MaximumLength(PartyEntity.NotesMaxLength);
        RuleFor(p => p.RegistrationType).Must(t => t is null || RegistrationTypes.All.Contains(t)).WithErrorCode(PartyDomainErrors.RegistrationTypeInvalid)
            .WithMessage($"Registration type must be one of {string.Join(", ", RegistrationTypes.All)}.");
        RuleFor(p => p.OtherTaxId).MaximumLength(PartyEntity.OtherTaxIdMaxLength);
        RuleFor(p => p.StateCode).MaximumLength(PartyEntity.StateCodeMaxLength);

        // State is required except for Overseas; walk-in and Consumer parties may leave it empty (PartyMaster.md §1.2).
        RuleFor(p => p.StateCode).NotEmpty().When(p => string.IsNullOrWhiteSpace(p.Gstin) && p.EffectiveRegistrationType is RegistrationTypes.Registered
                or RegistrationTypes.Composition or RegistrationTypes.Unregistered)
            .WithErrorCode(PartyErrors.StateRequired).WithMessage("Choose the party's state (place of supply).");
        RuleFor(p => p.ReceivableAccountId).NotEmpty().When(p => PartyTypes.IsCustomer(p.PartyType ?? string.Empty))
            .WithErrorCode(PartyErrors.ControlAccountInvalid).WithMessage("Customers need a receivable control account.");
        RuleFor(p => p.PayableAccountId).NotEmpty().When(p => PartyTypes.IsSupplier(p.PartyType ?? string.Empty))
            .WithErrorCode(PartyErrors.ControlAccountInvalid).WithMessage("Suppliers need a payable control account.");
        RuleFor(p => p.ReceivableAccountIds).Must(HasValidAccounts).WithErrorCode(PartyDomainErrors.ControlAccountDuplicate)
            .WithMessage($"Receivable accounts must be distinct, non-empty and at most {PartyEntity.MaxControlAccountsPerKind}.");
        RuleFor(p => p.PayableAccountIds).Must(HasValidAccounts).WithErrorCode(PartyDomainErrors.ControlAccountDuplicate)
            .WithMessage($"Payable accounts must be distinct, non-empty and at most {PartyEntity.MaxControlAccountsPerKind}.");
        RuleForEach(p => p.Addresses).SetValidator(new AddressInputValidator());
        RuleFor(p => p.Addresses).Must(a => AddressListRules.HasUniqueTypes(a)).WithErrorCode("address.type_duplicate")
            .WithMessage("Each address type may be used only once.");
        RuleFor(p => p.Contacts).Must(c => c is null || (c.Count <= PartyEntity.MaxContacts && c.Count(x => x.IsPrimary) <= 1))
            .WithErrorCode(PartyDomainErrors.ContactInvalid).WithMessage($"At most {PartyEntity.MaxContacts} contacts and at most one primary contact.");
        RuleForEach(p => p.Contacts).ChildRules(c =>
        {
            c.RuleFor(x => x.Name).NotEmpty().MaximumLength(PartyContact.NameMaxLength);
            c.RuleFor(x => x.Role).MaximumLength(PartyContact.RoleMaxLength);
            c.RuleFor(x => x.Mobile).MaximumLength(PartyEntity.MobileMaxLength);
            c.RuleFor(x => x.Email).MaximumLength(PartyEntity.EmailMaxLength).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        });
        RuleFor(p => p.BranchUnitIds).Must(ids => ids is null || (ids.Count <= 200 && ids.All(id => id != Guid.Empty)))
            .WithErrorCode("party.branch_invalid").WithMessage("Branch ids must be valid (at most 200).");
    }

    private static bool HasValidAccounts(IReadOnlyList<Guid>? ids) =>
        ids is null || (ids.Count <= PartyEntity.MaxControlAccountsPerKind && ids.All(id => id != Guid.Empty) && ids.Distinct().Count() == ids.Count);
}

/// <summary>Filters and order shared by the party list and its export.</summary>
/// <remarks><c>Type</c>: <c>Customer</c> (customers and both) or <c>Supplier</c> (suppliers and both); null = every party the user may view.</remarks>
public sealed record PartyCriteria(string? Search = null, string? Type = null, string? SupplierType = null, string? Category = null, bool? Active = null, string? SortBy = null, string? SortDirection = null)
{
    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["search"] = Search, ["type"] = Type, ["supplierType"] = SupplierType, ["category"] = Category, ["active"] = Active, ["sortBy"] = SortBy, ["sortDirection"] = SortDirection,
    };
}

public sealed class PartyCriteriaValidator : AbstractValidator<PartyCriteria>
{
    public PartyCriteriaValidator()
    {
        RuleFor(c => c.Search).ValidSearchText();
        RuleFor(c => c.Type).Must(t => t is null or PartyTypes.Customer or PartyTypes.Supplier).WithErrorCode(PartyDomainErrors.TypeInvalid)
            .WithMessage("Type must be Customer or Supplier.");
        RuleFor(c => c.SupplierType).Must(t => t is null || SupplierTypes.All.Contains(t)).WithErrorCode(PartyDomainErrors.SupplierTypeInvalid)
            .WithMessage($"Supplier type must be one of {string.Join(", ", SupplierTypes.All)}.");
        RuleFor(c => c.SortBy).ValidSortBy(PartySortFields.All);
        RuleFor(c => c.SortDirection).ValidSortDirection();
    }
}

/// <summary>An address of a party in an answer.</summary>
public sealed record PartyAddressDto(string AddressTypeCode, string Line1, string? Line2, string? City, string? Region, string? PostalCode, string? CountryCode)
{
    public static PartyAddressDto From(PartyAddress a) => new(a.AddressTypeCode, a.Address.Line1, a.Address.Line2, a.Address.City, a.Address.Region, a.Address.PostalCode, a.Address.CountryCode);
}

public sealed record PartyContactDto(string Name, string? Role, string? Mobile, string? Email, bool IsPrimary);

public sealed record PartyTermsDto(int CreditDays, decimal? CreditLimit, string? DefaultPaymentMode, decimal? EarlyDiscountPercent, int? EarlyDiscountDays);

/// <summary>A party with masked tax ids.</summary>
public sealed record PartyDto(
    Guid Id,
    string Code,
    string Name,
    string DisplayName,
    string PartyType,
    string? SupplierType,
    string? Category,
    bool IsWalkIn,
    Guid? WalkInUnitId,
    string? Email,
    string? Mobile,
    string? Notes,
    string RegistrationType,
    string? GstinMasked,
    string? PanMasked,
    string? StateCode,
    string? OtherTaxIdMasked,
    bool HasGstin,
    PartyTermsDto Terms,
    Guid? ReceivableAccountId,
    Guid? PayableAccountId,
    IReadOnlyList<Guid> ReceivableAccountIds,
    IReadOnlyList<Guid> PayableAccountIds,
    IReadOnlyList<PartyAddressDto> Addresses,
    IReadOnlyList<PartyContactDto> Contacts,
    IReadOnlyList<Guid> BranchUnitIds,
    bool Active,
    long SnapshotVersion,
    uint RowVersion,
    IReadOnlyList<string> Warnings);

/// <summary>A row of the party list (tax ids masked).</summary>
public sealed record PartyListItemDto(
    Guid Id,
    string Code,
    string Name,
    string DisplayName,
    string PartyType,
    string? SupplierType,
    string? Category,
    bool IsWalkIn,
    string RegistrationType,
    string? StateCode,
    string? GstinMasked,
    string? Mobile,
    int CreditDays,
    bool Active,
    uint RowVersion);

/// <summary>The unmasked tax details (reveal, audited).</summary>
public sealed record PartyTaxDetailsDto(Guid PartyId, string RegistrationType, string? Gstin, string? Pan, string? StateCode, string? OtherTaxId);

/// <summary>Usage of a party (code / type lock on the form).</summary>
public sealed record PartyUsageDto(Guid PartyId, bool Used, bool UsedAsCustomer, bool UsedAsSupplier);
