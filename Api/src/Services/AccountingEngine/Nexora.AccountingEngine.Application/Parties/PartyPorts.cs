using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Error codes of parties and open items (ReceivablesPayables.md).</summary>
public static class PartyErrors
{
    public const string CodeInvalid = "party.code_invalid";
    public const string CodeExists = "party.code_exists";
    public const string CodeLocked = "party.code_locked";
    public const string TypeInvalid = "party.type_invalid";
    public const string ControlAccountInvalid = "party.control_account_invalid";
    public const string ControlAccountDuplicate = "party.control_account_duplicate";
    public const string Unknown = "party.unknown";
    public const string Inactive = "party.inactive";
    public const string TypeMismatch = "party.type_mismatch";
    public const string PartyRequired = "journal.party_required";
    public const string PartyNotAllowed = "journal.party_not_allowed";
    public const string PartyMissing = "journal.party_missing";
    public const string Allocated = "journal.allocated";

    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);
}

/// <summary>Sortable fields of the party list.</summary>
public static class PartySortFields
{
    public const string Code = "code";
    public const string Name = "name";
    public const string PartyType = "partyType";
    public const string Active = "active";

    public static IReadOnlyList<string> All { get; } = [Code, Name, PartyType, Active];
}

/// <summary>A page request of the party list.</summary>
public sealed record PartySearch(Guid OrganizationId, string? Search, string? PartyType, string? Category, bool? Active, string? SortBy, bool Descending, int PageNumber, int PageSize);

/// <summary>A page request of open items (oldest due first).</summary>
public sealed record OpenItemSearch(Guid OrganizationId, Guid? PartyId, Guid? LedgerAccountId, IReadOnlyList<string>? Statuses, string? Side, DateOnly? DueBefore, int PageNumber, int PageSize);

/// <summary>Open balance and item count of a party (non-reversed open items; debit positive).</summary>
public sealed record PartyBalance(decimal Balance, int OpenItemCount);

/// <summary>A posted party line for the party ledger.</summary>
public sealed record PartyLedgerRow(
    DateOnly PostingDate,
    string JournalNumber,
    string JournalType,
    Guid JournalId,
    Guid LedgerAccountId,
    string? DocumentRef,
    string Description,
    decimal Debit,
    decimal Credit);

/// <summary>One control account in the verify answer: GL of party lines vs. open items, and lines without party.</summary>
public sealed record OpenItemVerifyRow(Guid LedgerAccountId, decimal PartyLinesBalance, decimal OpenItemsBalance, decimal UnassignedBalance);

/// <summary>Persistence of parties.</summary>
public interface IPartyRepository
{
    /// <summary>A party of the company with its addresses and control accounts (tracked), or null.</summary>
    Task<Party?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>Parties of the company by id (not tracked); unknown ids are absent.</summary>
    Task<IReadOnlyDictionary<Guid, Party>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken);

    /// <summary>Active parties of the company by code with their control accounts (line-grid / voucher options).</summary>
    Task<IReadOnlyList<Party>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Whether a journal line or an open item refers to the party.</summary>
    Task<bool> IsUsedAsync(Guid partyId, CancellationToken cancellationToken);

    Task<PagedResult<Party>> SearchAsync(PartySearch search, CancellationToken cancellationToken);

    /// <summary>Open balance per party (open items, all branches of the caller's scope).</summary>
    Task<IReadOnlyDictionary<Guid, PartyBalance>> BalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken);

    void Add(Party party);

    void RemoveAddresses(IEnumerable<Address> addresses);

    void ExpectVersion(Party party, uint rowVersion);
}

/// <summary>Persistence of open items and the party-ledger / verify reads.</summary>
public interface IOpenItemRepository
{
    void Add(OpenItem item);

    /// <summary>Open items created by a journal (tracked).</summary>
    Task<IReadOnlyList<OpenItem>> ListForJournalAsync(Guid journalId, CancellationToken cancellationToken);

    Task<PagedResult<OpenItem>> SearchAsync(OpenItemSearch search, CancellationToken cancellationToken);

    /// <summary>Σ (debit − credit) of the party's posted lines dated before <paramref name="before"/>.</summary>
    Task<decimal> LedgerOpeningAsync(Guid organizationId, Guid partyId, Guid? accountId, DateOnly before, CancellationToken cancellationToken);

    /// <summary>The party's posted lines in date / number order.</summary>
    Task<IReadOnlyList<PartyLedgerRow>> LedgerAsync(Guid organizationId, Guid partyId, Guid? accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Per control account that has party lines: balances of party lines, open items and lines without party.</summary>
    Task<IReadOnlyList<OpenItemVerifyRow>> VerifyAsync(Guid organizationId, Guid? accountId, CancellationToken cancellationToken);
}

/// <summary>An address of a party in an answer.</summary>
public sealed record PartyAddressDto(string AddressTypeCode, string Line1, string? Line2, string? City, string? Region, string? PostalCode, string? CountryCode);

public sealed record PartyDto(
    Guid Id,
    string Code,
    string Name,
    string PartyType,
    string? Category,
    string? TaxIdMasked,
    bool HasTaxId,
    string? Email,
    string? Phone,
    int CreditDays,
    Guid? ReceivableAccountId,
    Guid? PayableAccountId,
    IReadOnlyList<Guid> ReceivableAccountIds,
    IReadOnlyList<Guid> PayableAccountIds,
    bool Active,
    decimal Balance,
    int OpenItemCount,
    bool IsUsed,
    IReadOnlyList<PartyAddressDto> Addresses,
    uint RowVersion);

public sealed record PartyListItemDto(
    Guid Id,
    string Code,
    string Name,
    string PartyType,
    string? Category,
    string? TaxIdMasked,
    int CreditDays,
    bool Active,
    decimal Balance,
    int OpenItemCount,
    uint RowVersion);

public sealed record OpenItemDto(
    Guid Id,
    Guid PartyId,
    string? PartyCode,
    string? PartyName,
    Guid LedgerAccountId,
    Guid OrganizationUnitId,
    Guid JournalId,
    string JournalNumber,
    string Kind,
    string Side,
    string? DocumentRef,
    DateOnly DocumentDate,
    DateOnly DueDate,
    decimal OriginalAmount,
    decimal OpenAmount,
    string Status,
    uint RowVersion);

public sealed record PartyLedgerLineDto(DateOnly PostingDate, string JournalNumber, string JournalType, Guid JournalId, Guid LedgerAccountId, string? AccountCode, string? DocumentRef, string Description, decimal Debit, decimal Credit, decimal Balance);

public sealed record PartyLedgerDto(Guid PartyId, string Code, string Name, DateOnly From, DateOnly To, decimal OpeningBalance, IReadOnlyList<PartyLedgerLineDto> Lines, decimal ClosingBalance);

public sealed record OpenItemVerifyDto(Guid LedgerAccountId, string? AccountCode, string? AccountName, decimal PartyLinesBalance, decimal OpenItemsBalance, decimal UnassignedBalance, decimal Difference);

/// <summary>Masking of sensitive values in lists, details and exports (Phase2B_Overview.md §4.7).</summary>
public static class SensitiveValues
{
    public static string? Mask(string? value) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= 4 ? new string('•', value.Length) : $"••••{value[^4..]}";
}

/// <summary>Field rules of a party request (the domain re-checks type and control accounts).</summary>
public sealed class PartyInputValidator : AbstractValidator<PartyInput>
{
    public PartyInputValidator()
    {
        RuleFor(p => p.Code).Must(c => !string.IsNullOrWhiteSpace(c) && PartyCodes.IsValid(c.Trim())).WithErrorCode(PartyErrors.CodeInvalid)
            .WithMessage("Code must be 1-30 letters, digits, '.', '-' or '_'.");
        RuleFor(p => p.Name).NotEmpty().MaximumLength(Party.NameMaxLength);
        RuleFor(p => p.PartyType).Must(t => PartyTypes.All.Contains(t)).WithErrorCode(PartyErrors.TypeInvalid)
            .WithMessage($"Party type must be one of {string.Join(", ", PartyTypes.All)}.");
        RuleFor(p => p.Category).MaximumLength(Party.CategoryMaxLength);
        RuleFor(p => p.TaxId).MaximumLength(Party.TaxIdMaxLength);
        RuleFor(p => p.Email).MaximumLength(Party.EmailMaxLength).EmailAddress().When(p => !string.IsNullOrWhiteSpace(p.Email));
        RuleFor(p => p.Phone).MaximumLength(Party.PhoneMaxLength);
        RuleFor(p => p.CreditDays).InclusiveBetween(0, Party.MaxCreditDays);
        RuleFor(p => p.ReceivableAccountId).NotEmpty().When(p => PartyTypes.IsCustomer(p.PartyType ?? string.Empty))
            .WithErrorCode(PartyErrors.ControlAccountInvalid).WithMessage("Customers need a receivable control account.");
        RuleFor(p => p.PayableAccountId).NotEmpty().When(p => PartyTypes.IsSupplier(p.PartyType ?? string.Empty))
            .WithErrorCode(PartyErrors.ControlAccountInvalid).WithMessage("Suppliers need a payable control account.");
        RuleFor(p => p.ReceivableAccountIds).Must(HasValidAccounts).WithErrorCode(PartyErrors.ControlAccountDuplicate)
            .WithMessage($"Receivable accounts must be distinct, non-empty and at most {Party.MaxControlAccountsPerKind}.");
        RuleFor(p => p.PayableAccountIds).Must(HasValidAccounts).WithErrorCode(PartyErrors.ControlAccountDuplicate)
            .WithMessage($"Payable accounts must be distinct, non-empty and at most {Party.MaxControlAccountsPerKind}.");
        RuleForEach(p => p.Addresses).SetValidator(new AddressInputValidator());
        RuleFor(p => p.Addresses).Must(a => AddressListRules.HasUniqueTypes(a)).WithErrorCode("address.type_duplicate")
            .WithMessage("Each address type may be used only once.");
    }

    private static bool HasValidAccounts(IReadOnlyList<Guid>? ids) =>
        ids is null || (ids.Count <= Party.MaxControlAccountsPerKind && ids.All(id => id != Guid.Empty) && ids.Distinct().Count() == ids.Count);
}

/// <summary>A party in a create or update request.</summary>
public sealed record PartyInput(
    string Code,
    string Name,
    string PartyType,
    string? Category,
    string? TaxId,
    string? Email,
    string? Phone,
    int CreditDays,
    Guid? ReceivableAccountId,
    Guid? PayableAccountId,
    IReadOnlyList<AddressInput>? Addresses,
    IReadOnlyList<Guid>? ReceivableAccountIds = null,
    IReadOnlyList<Guid>? PayableAccountIds = null)
{
    /// <remarks>
    /// <c>ReceivableAccountId</c> / <c>PayableAccountId</c> are the defaults; the lists hold every assigned account of the kind
    /// (the default is added when missing). Omitted lists keep only the default, as before.
    /// </remarks>
    public PartyDetails ToDetails() =>
        new(Code.Trim(), Name.Trim(), PartyType, Category, TaxId, Email, Phone, CreditDays, ReceivableAccountId, PayableAccountId, ReceivableAccountIds, PayableAccountIds);
}

/// <summary>Party codes follow the Phase 2A code rules.</summary>
public static partial class PartyCodes
{
    public static bool IsValid(string code) => CodePattern().IsMatch(code);

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9._-]{1,30}$")]
    private static partial System.Text.RegularExpressions.Regex CodePattern();
}
