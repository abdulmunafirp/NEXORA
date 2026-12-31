using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.Party.Domain.Kyc;
using Nexora.Party.Domain.Migration;
using Nexora.Party.Domain.Organizations;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application;

/// <summary>Error codes of the Party service (PartyMaster.md).</summary>
public static class PartyErrors
{
    public const string CodeInvalid = "party.code_invalid";
    public const string CodeRequired = "party.code_required";
    public const string CodeDuplicate = "party.code_duplicate";
    public const string CodeLocked = "party.code_locked";
    public const string TypeInUse = "party.type_in_use";
    public const string GstinDuplicate = "party.gstin_duplicate";
    public const string StateMismatch = "party.state_mismatch";
    public const string StateRequired = "party.state_required";
    public const string ControlAccountInvalid = "party.control_account_invalid";
    public const string WalkInExists = "party.walkin_exists";
    public const string WalkInRule = "party.walkin_rule";
    public const string KycNumberInvalid = "party.kyc_number_invalid";
    public const string KycTypeUnknown = "party.kyc_type_unknown";
    public const string KycVerifierSame = "party.kyc_verifier_same";
    public const string StatusUnchanged = "party.status_unchanged";
    public const string Moved = "party.moved";
    public const string NotMigrated = "party.company_not_migrated";

    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);

    /// <summary>
    /// Domain rules that check what the client sent (PartyMaster.md §1.2–§1.7: type, tax ids, terms, accounts, contacts,
    /// addresses, walk-in fields) and the request field each one belongs to. They are answered with 400 like the
    /// validators, not with 422.
    /// </summary>
    private static readonly Dictionary<string, string> InputRuleFields = new(StringComparer.Ordinal)
    {
        [Domain.Parties.PartyDomainErrors.TypeInvalid] = "partyType",
        [Domain.Parties.PartyDomainErrors.SupplierTypeInvalid] = "supplierType",
        [Domain.Parties.PartyDomainErrors.RegistrationTypeInvalid] = "registrationType",
        [Domain.Parties.PartyDomainErrors.GstinInvalid] = "gstin",
        [Domain.Parties.PartyDomainErrors.GstinRequired] = "gstin",
        [Domain.Parties.PartyDomainErrors.PanInvalid] = "pan",
        [Domain.Parties.PartyDomainErrors.PanMismatch] = "pan",
        [Domain.Parties.PartyDomainErrors.StateMismatch] = "stateCode",
        [Domain.Parties.PartyDomainErrors.StateRequired] = "stateCode",
        [Domain.Parties.PartyDomainErrors.TermsInvalid] = "terms",
        [Domain.Parties.PartyDomainErrors.ControlAccountInvalid] = "controlAccounts",
        [Domain.Parties.PartyDomainErrors.ControlAccountDuplicate] = "controlAccounts",
        [Domain.Parties.PartyDomainErrors.ContactInvalid] = "contacts",
        [Domain.Parties.PartyDomainErrors.BillingAddressRequired] = "addresses",
        [Domain.Parties.PartyDomainErrors.WalkInRule] = "party",
        ["address.type_duplicate"] = "addresses",
    };

    /// <summary>True when the domain rule checks client input (answered with 400).</summary>
    public static bool IsInputRule(Nexora.BuildingBlocks.Domain.DomainException exception) => InputRuleFields.ContainsKey(exception.Code);

    /// <summary>The input rule as a validation failure on its field.</summary>
    public static ValidationException AsValidation(Nexora.BuildingBlocks.Domain.DomainException exception) =>
        Invalid(exception.Code, InputRuleFields[exception.Code], exception.Message);
}

/// <summary>Masking of sensitive values in lists, details, exports and audit values (Phase4_Overview.md §4.6).</summary>
public static class SensitiveValues
{
    public static string? Mask(string? value) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= 4 ? new string('•', value.Length) : $"••••{value[^4..]}";
}

/// <summary>A page request of the party list.</summary>
public sealed record PartySearch(
    Guid OrganizationId,
    string? Search,
    string? Side,
    string? SupplierType,
    string? Category,
    bool? Active,
    string? SortBy,
    bool Descending,
    int PageNumber,
    int PageSize,
    IReadOnlyList<Guid>? VisibleUnitIds);

/// <summary>Sortable fields of the party list.</summary>
public static class PartySortFields
{
    public const string Code = "code";
    public const string Name = "name";
    public const string PartyType = "partyType";
    public const string Category = "category";
    public const string Active = "active";

    public static IReadOnlyList<string> All { get; } = [Code, Name, PartyType, Category, Active];
}

/// <summary>Persistence of parties.</summary>
public interface IPartyRepository
{
    /// <summary>A party of the company with every child collection (tracked), or null.</summary>
    Task<PartyEntity?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>Parties by id with terms, accounts, addresses and branches (not tracked); unknown ids are absent.</summary>
    Task<IReadOnlyList<PartyEntity>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken);

    Task<bool> ActiveGstinExistsAsync(Guid organizationId, string gstin, Guid? exceptId, CancellationToken cancellationToken);

    Task<bool> WalkInExistsAsync(Guid organizationId, Guid? unitId, CancellationToken cancellationToken);

    Task<PagedResult<PartyEntity>> SearchAsync(PartySearch search, CancellationToken cancellationToken);

    /// <summary>Type-ahead for <c>PartyLookup.Search</c> (code prefix or name contains).</summary>
    Task<IReadOnlyList<PartyEntity>> LookupAsync(Guid organizationId, string? text, string? side, string? supplierType, Guid? unitId, bool includeInactive, int take,
        IReadOnlyList<Guid>? visibleUnitIds, CancellationToken cancellationToken);

    /// <summary>The next value of a code sequence (row lock in the caller's transaction; the row is created on first use).</summary>
    Task<long> NextCodeValueAsync(Guid organizationId, string sequenceKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken);

    /// <summary>Ids of parties of the company that have at least one verified active KYC record.</summary>
    Task<IReadOnlySet<Guid>> WithVerifiedKycAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary>Every party of a company (tracked) for the migration import, by id.</summary>
    Task<IReadOnlyDictionary<Guid, PartyEntity>> GetForImportAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Ids of every party of a company (snapshot publishing after the switch).</summary>
    Task<IReadOnlyList<Guid>> ListIdsAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(PartyEntity party);

    void RemoveAddresses(IEnumerable<Address> addresses);

    void ExpectVersion(PartyEntity party, uint rowVersion);

    /// <summary>Discards tracked changes (a migration page that failed).</summary>
    void Clear();
}

/// <summary>Persistence of KYC types and records.</summary>
public interface IKycRepository
{
    Task<IReadOnlyList<KycDocumentType>> ListTypesAsync(CancellationToken cancellationToken);

    Task<KycDocumentType?> GetTypeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>KYC records of a party, newest first (tracked when <paramref name="track"/>).</summary>
    Task<IReadOnlyList<PartyKyc>> ListAsync(Guid partyId, bool track, CancellationToken cancellationToken);

    void Add(PartyKyc kyc);
}

/// <summary>Persistence of the migration state per company.</summary>
public interface IPartyMigrationRepository
{
    Task<PartyMigrationRun?> GetAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PartyMigrationRun>> ListAsync(CancellationToken cancellationToken);

    void Add(PartyMigrationRun run);

    /// <summary>Inserts a row unless one exists (committed immediately, outside the unit of work).</summary>
    Task InsertIfMissingAsync(PartyMigrationRun run, CancellationToken cancellationToken);

    /// <summary>
    /// Claims the company for a run (Pending / Failed / Migrated / Running older than 15 minutes → Running, attempts + 1); false
    /// when another runner holds it. Committed immediately. The runner claims only companies the Engine still lists in
    /// <c>Engine</c> mode, so a <c>Migrated</c> row is re-claimed only when the Engine holds the master again (the
    /// Development-only engine-mode hook of PM-12 / PM-13); the Engine's mode is the source of truth.
    /// </summary>
    Task<bool> TryClaimAsync(Guid organizationId, string actor, DateTimeOffset at, CancellationToken cancellationToken);
}

/// <summary>Persistence of the organisation projection.</summary>
public interface IPartyOrganizationRepository
{
    Task<PartyOrganization?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PartyOrganization organization);

    Task InsertIfMissingAsync(PartyOrganization organization, CancellationToken cancellationToken);
}

/// <summary>Reads an organisation unit from User Administration (gRPC <c>OrganizationService</c>, service token).</summary>
public interface IOrganizationDirectory
{
    /// <returns>Null when the unit does not exist.</returns>
    Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Facts of a ledger account (Accounting Configuration <c>AccountLookup</c>).</summary>
public sealed record AccountFacts(Guid Id, bool Found, string Code, string Name, bool Active, bool IsPostingAllowed, string? ControlKind);

/// <summary>Chart lookups (service token).</summary>
public interface IChartLookup
{
    Task<IReadOnlyDictionary<Guid, AccountFacts>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    /// <summary>Active, posting-allowed accounts with control kind Receivable or Payable (party form options).</summary>
    Task<IReadOnlyList<AccountFacts>> GetControlAccountsAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>A GST state / union territory (Accounting Configuration tax regions).</summary>
public sealed record TaxRegionFacts(string Code, string Name, string IntraStateComponent, bool Active);

/// <summary>Tax regions (cached, Accounting Configuration <c>TaxService.GetRegions</c>).</summary>
public interface ITaxRegions
{
    Task<IReadOnlyList<TaxRegionFacts>> GetAsync(CancellationToken cancellationToken);
}

/// <summary>Usage of a party by the documents that reference it (Engine now; Purchasing and Sales from C5 / C8).</summary>
public sealed record PartyUsageFacts(bool Used, bool UsedAsCustomer, bool UsedAsSupplier);

public interface IPartyUsage
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">An owner did not answer.</exception>
    Task<PartyUsageFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken);
}

/// <summary>A 2B party exported by the Engine (PartyMaster.md §1.8).</summary>
public sealed record ExportedParty(
    Guid Id,
    string Code,
    string Name,
    string PartyType,
    string? Category,
    string? TaxId,
    string? Email,
    string? Phone,
    int CreditDays,
    bool Active,
    IReadOnlyList<ExportedControlAccount> ControlAccounts,
    IReadOnlyList<ExportedAddress> Addresses);

public sealed record ExportedControlAccount(string Kind, Guid LedgerAccountId, bool IsDefault, int SortOrder);

public sealed record ExportedAddress(string TypeCode, string Line1, string? Line2, string? City, string? Region, string? PostalCode, string? CountryCode);

public sealed record ExportPage(IReadOnlyList<ExportedParty> Parties, bool HasMore, Guid? LastId, string Mode);

/// <summary>Answer of the Engine switch.</summary>
public sealed record SwitchResult(string Result, IReadOnlyList<Guid> ChangedIds, IReadOnlyList<Guid> MissingIds, IReadOnlyList<Guid> ExtraIds, int EngineCount);

/// <summary>The Engine side of the migration (gRPC <c>PartyMigration</c>, service token).</summary>
public interface IPartyMigrationSource
{
    Task<IReadOnlyList<(Guid OrganizationId, int PartyCount)>> ListCompaniesAsync(CancellationToken cancellationToken);

    Task<ExportPage> ExportAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    Task<SwitchResult> SwitchAsync(Guid organizationId, string checksum, IReadOnlyDictionary<Guid, string> rowHashes, CancellationToken cancellationToken);
}

/// <summary>Effective Party settings of a company.</summary>
public sealed record PartySettings(string CodeMode, string CustomerFormat, string SupplierFormat, bool GstinRequired, bool KycIndependent);

public interface IPartySettings
{
    Task<PartySettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>A permission check that does not throw (optional parts of an answer, e.g. the GSTIN in a lookup).</summary>
public interface IPermissionProbe
{
    Task<bool> HasAsync(string permission, CancellationToken cancellationToken);
}
