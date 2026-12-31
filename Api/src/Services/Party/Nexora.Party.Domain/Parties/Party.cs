using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.BuildingBlocks.Domain.Tax;

namespace Nexora.Party.Domain.Parties;

/// <summary>Party types (PartyMaster.md §1.1).</summary>
public static class PartyTypes
{
    public const string Customer = "Customer";
    public const string Supplier = "Supplier";
    public const string Both = "Both";

    public static IReadOnlyList<string> All { get; } = [Customer, Supplier, Both];

    public static bool IsCustomer(string type) => type is Customer or Both;

    public static bool IsSupplier(string type) => type is Supplier or Both;
}

/// <summary>Supplier types; <see cref="JobWorker"/> marks a karigar.</summary>
public static class SupplierTypes
{
    public const string Trade = "Trade";
    public const string BullionDealer = "BullionDealer";
    public const string JobWorker = "JobWorker";
    public const string Service = "Service";

    public static IReadOnlyList<string> All { get; } = [Trade, BullionDealer, JobWorker, Service];
}

/// <summary>GST registration types (PartyMaster.md §1.2).</summary>
public static class RegistrationTypes
{
    public const string Registered = "Registered";
    public const string Composition = "Composition";
    public const string Unregistered = "Unregistered";
    public const string Consumer = "Consumer";
    public const string Overseas = "Overseas";

    public static IReadOnlyList<string> All { get; } = [Registered, Composition, Unregistered, Consumer, Overseas];

    /// <summary>Types that carry a GSTIN (required when <c>parties.gstin.required-for-registered</c> is true).</summary>
    public static bool NeedsGstin(string type) => type is Registered or Composition;
}

/// <summary>Default payment modes of party terms.</summary>
public static class PaymentModes
{
    public const string Credit = "Credit";

    public static IReadOnlyList<string> All { get; } = ["Cash", "Card", "Upi", "BankTransfer", "Cheque", Credit];
}

/// <summary>The control kinds a party account can have.</summary>
public static class PartyControlKinds
{
    public const string Receivable = "Receivable";
    public const string Payable = "Payable";
}

/// <summary>Error codes of the domain rules (PartyMaster.md).</summary>
public static class PartyDomainErrors
{
    public const string TypeInvalid = "party.type_invalid";
    public const string SupplierTypeInvalid = "party.supplier_type_invalid";
    public const string RegistrationTypeInvalid = "party.registration_type_invalid";
    public const string GstinInvalid = "party.gstin_invalid";
    public const string GstinRequired = "party.gstin_required";
    public const string PanInvalid = "party.pan_invalid";
    public const string PanMismatch = "party.pan_mismatch";
    public const string StateMismatch = "party.state_mismatch";
    public const string StateRequired = "party.state_required";
    public const string TermsInvalid = "party.terms_invalid";
    public const string ControlAccountInvalid = "party.control_account_invalid";
    public const string ControlAccountDuplicate = "party.control_account_duplicate";
    public const string ContactInvalid = "party.contact_invalid";
    public const string BillingAddressRequired = "party.billing_address_required";
    public const string WalkInRule = "party.walkin_rule";
}

/// <summary>Payment terms (table <c>party_terms</c>, 1:1 with the party).</summary>
public sealed record PartyTermsDetails(int CreditDays, decimal? CreditLimit, string? DefaultPaymentMode, decimal? EarlyDiscountPercent, int? EarlyDiscountDays);

/// <summary>A contact person as entered.</summary>
public sealed record PartyContactDetails(string Name, string? Role, string? Mobile, string? Email, bool IsPrimary);

/// <summary>An address wanted for one address type of a party.</summary>
public sealed record PartyAddressInput(string AddressTypeCode, AddressDetails Details);

/// <summary>
/// Editable fields of a party after field validation (application layer). Account lists hold the additional accounts; the
/// defaults are added when missing.
/// </summary>
public sealed record PartyDetails(
    string Code,
    string Name,
    string? DisplayName,
    string PartyType,
    string? SupplierType,
    string? Category,
    string? Email,
    string? Mobile,
    string? Notes,
    string RegistrationType,
    string? Gstin,
    string? Pan,
    string? StateCode,
    string? OtherTaxId,
    PartyTermsDetails Terms,
    Guid? DefaultReceivableAccountId,
    Guid? DefaultPayableAccountId,
    IReadOnlyList<Guid>? ReceivableAccountIds,
    IReadOnlyList<Guid>? PayableAccountIds,
    IReadOnlyList<PartyContactDetails>? Contacts,
    IReadOnlyList<Guid>? BranchUnitIds);

/// <summary>
/// A customer, supplier or both of one company (PartyMaster.md §1.1–§1.7). Company-level; the optional branch restriction
/// limits who sees it. Rules that need other rows or services (unique code / GSTIN, state codes, control accounts, usage)
/// are checked by the use cases; this aggregate keeps its own invariants. No delete – deactivate only.
/// </summary>
public sealed class Party : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int CategoryMaxLength = 30;
    public const int EmailMaxLength = 256;
    public const int MobileMaxLength = 20;
    public const int NotesMaxLength = 1000;
    public const int OtherTaxIdMaxLength = 50;
    public const int StateCodeMaxLength = 10;
    public const int MaxCreditDays = 3650;
    public const int MaxControlAccountsPerKind = 20;
    public const int MaxContacts = 10;
    public const string WalkInName = "Walk-in Customer";
    public const string WalkInCategory = "RETAIL";

    private readonly List<PartyAddress> addresses = [];
    private readonly List<PartyControlAccount> controlAccounts = [];
    private readonly List<PartyContact> contacts = [];
    private readonly List<PartyBranchAccess> branchAccess = [];

    private Party()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string PartyType { get; private set; } = PartyTypes.Customer;

    public string? SupplierType { get; private set; }

    public string? Category { get; private set; }

    public bool IsWalkIn { get; private set; }

    public Guid? WalkInUnitId { get; private set; }

    public string? Email { get; private set; }

    public string? Mobile { get; private set; }

    public string? Notes { get; private set; }

    public string RegistrationType { get; private set; } = RegistrationTypes.Unregistered;

    /// <summary>Sensitive: masked everywhere except the audited reveal.</summary>
    public string? Gstin { get; private set; }

    /// <summary>Sensitive.</summary>
    public string? Pan { get; private set; }

    public string? StateCode { get; private set; }

    /// <summary>Sensitive.</summary>
    public string? OtherTaxId { get; private set; }

    /// <summary>Version of the last <c>PartySnapshotV1</c>; +1 on every change.</summary>
    public long SnapshotVersion { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public PartyTerms Terms { get; private set; } = null!;

    public IReadOnlyCollection<PartyAddress> Addresses => addresses;

    public IReadOnlyCollection<PartyControlAccount> ControlAccounts => controlAccounts;

    public IReadOnlyCollection<PartyContact> Contacts => contacts;

    public IReadOnlyCollection<PartyBranchAccess> BranchAccess => branchAccess;

    public Guid? DefaultReceivableAccountId => DefaultOf(PartyControlKinds.Receivable);

    public Guid? DefaultPayableAccountId => DefaultOf(PartyControlKinds.Payable);

    public static Party Create(Guid organizationId, PartyDetails details) => Create(Guid.CreateVersion7(), organizationId, details);

    /// <summary>Creates a party with a given id (migration import keeps the 2B Engine id, P4-Q1).</summary>
    public static Party Create(Guid id, Guid organizationId, PartyDetails details)
    {
        var party = new Party { Id = id, OrganizationId = organizationId, Active = true, SnapshotVersion = 1 };
        party.Terms = new PartyTerms(id);
        party.Update(details);
        return party;
    }

    /// <summary>The walk-in customer of a company (null unit) or of one branch (P4-Q16).</summary>
    public static Party CreateWalkIn(Guid organizationId, Guid? unitId, string code, Guid receivableAccountId)
    {
        var party = new Party { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true, SnapshotVersion = 1, IsWalkIn = true, WalkInUnitId = unitId };
        party.Terms = new PartyTerms(party.Id);
        party.Update(new PartyDetails(code, WalkInName, WalkInName, PartyTypes.Customer, null, WalkInCategory, null, null, null, RegistrationTypes.Consumer,
            null, null, null, null, new PartyTermsDetails(0, 0m, null, null, null), receivableAccountId, null, null, null, null, unitId is { } unit ? [unit] : null));
        return party;
    }

    /// <summary>Replaces every editable field (the use case decides whether the code and the type may change).</summary>
    public void Update(PartyDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!PartyTypes.All.Contains(details.PartyType))
        {
            throw new DomainException(PartyDomainErrors.TypeInvalid, $"Party type must be one of {string.Join(", ", PartyTypes.All)}.");
        }

        var supplierType = Clean(details.SupplierType);
        if (PartyTypes.IsSupplier(details.PartyType) ? supplierType is null || !SupplierTypes.All.Contains(supplierType) : supplierType is not null)
        {
            throw new DomainException(PartyDomainErrors.SupplierTypeInvalid,
                $"Suppliers need a supplier type ({string.Join(", ", SupplierTypes.All)}); customers must not have one.");
        }

        if (!RegistrationTypes.All.Contains(details.RegistrationType))
        {
            throw new DomainException(PartyDomainErrors.RegistrationTypeInvalid, $"Registration type must be one of {string.Join(", ", RegistrationTypes.All)}.");
        }

        var (gstin, pan, state) = TaxDetails(details);
        Code = details.Code.Trim();
        Name = details.Name.Trim();
        DisplayName = Clean(details.DisplayName) ?? Name;
        PartyType = details.PartyType;
        SupplierType = supplierType;
        Category = Clean(details.Category)?.ToUpperInvariant();
        Email = Clean(details.Email);
        Mobile = Clean(details.Mobile);
        Notes = Clean(details.Notes);
        RegistrationType = details.RegistrationType;
        Gstin = gstin;
        Pan = pan;
        StateCode = state;
        OtherTaxId = Clean(details.OtherTaxId);
        Terms.Update(details.Terms);
        ReplaceControlAccounts(PartyControlKinds.Receivable, PartyTypes.IsCustomer(PartyType) ? details.DefaultReceivableAccountId : null, details.ReceivableAccountIds);
        ReplaceControlAccounts(PartyControlKinds.Payable, PartyTypes.IsSupplier(PartyType) ? details.DefaultPayableAccountId : null, details.PayableAccountIds);
        ReplaceContacts(details.Contacts ?? []);
        ReplaceBranches(IsWalkIn && WalkInUnitId is { } unit ? [unit] : details.BranchUnitIds ?? []);
        EnsureWalkInRules();
    }

    /// <summary>Records a change for the next <c>PartySnapshotV1</c>.</summary>
    public void NextVersion() => SnapshotVersion++;

    public void SetActive(bool active)
    {
        if (!active && IsWalkIn)
        {
            throw new DomainException(PartyDomainErrors.WalkInRule, "A walk-in customer cannot be deactivated.");
        }

        Active = active;
    }

    /// <summary>Takes over the migrated 2B active flag (import only; walk-ins do not exist in 2B).</summary>
    public void ImportActive(bool active) => Active = active;

    /// <summary>Registered and composition parties need a billing address (PartyMaster.md §1.3).</summary>
    public void EnsureBillingAddress()
    {
        if (RegistrationTypes.NeedsGstin(RegistrationType) && addresses.All(a => a.AddressTypeCode != AddressTypeCodes.Billing))
        {
            throw new DomainException(PartyDomainErrors.BillingAddressRequired, "Registered and composition parties need a BILLING address.");
        }
    }

    public IReadOnlyList<Guid> ControlAccountsOf(string controlKind) =>
        controlAccounts.Where(a => a.ControlKind == controlKind).OrderBy(a => a.IsDefault ? 0 : 1).ThenBy(a => a.SortOrder).Select(a => a.LedgerAccountId).ToList();

    public IReadOnlyList<Guid> BranchUnitIds => branchAccess.Select(b => b.UnitId).OrderBy(id => id).ToList();

    /// <summary>Whether a user limited to <paramref name="unitIds"/> may see the party (no restriction rows = everyone).</summary>
    public bool VisibleTo(IReadOnlyCollection<Guid> unitIds) => branchAccess.Count == 0 || branchAccess.Any(b => unitIds.Contains(b.UnitId));

    public PartyAddress? BillingAddress => addresses.Find(a => a.AddressTypeCode == AddressTypeCodes.Billing);

    /// <summary>Replaces the address list (type codes upper-case, each at most once). Returns the address rows to delete.</summary>
    public IReadOnlyList<Address> ReplaceAddresses(IReadOnlyCollection<PartyAddressInput> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var byType = wanted.GroupBy(w => w.AddressTypeCode.Trim().ToUpperInvariant()).ToList();
        if (byType.Any(g => g.Count() > 1))
        {
            throw new DomainException("address.type_duplicate", "Each address type may be used only once per party.");
        }

        var removed = addresses.Where(l => byType.All(g => g.Key != l.AddressTypeCode)).ToList();
        addresses.RemoveAll(removed.Contains);
        foreach (var group in byType)
        {
            var details = group.Single().Details;
            if (addresses.Find(l => l.AddressTypeCode == group.Key) is { } existing)
            {
                existing.Address.Update(details);
            }
            else
            {
                addresses.Add(new PartyAddress(Id, group.Key, Address.Create(details)));
            }
        }

        return removed.Select(l => l.Address).ToList();
    }

    private (string? Gstin, string? Pan, string? State) TaxDetails(PartyDetails details)
    {
        var gstin = GstinValidator.Normalize(details.Gstin);
        var pan = PanValidator.Normalize(details.Pan);
        var state = Clean(details.StateCode)?.ToUpperInvariant();
        if (gstin is not null)
        {
            if (!GstinValidator.IsValid(gstin))
            {
                throw new DomainException(PartyDomainErrors.GstinInvalid, "The GSTIN is not valid (15 characters, pattern and check character).");
            }

            if (details.RegistrationType is RegistrationTypes.Consumer or RegistrationTypes.Overseas or RegistrationTypes.Unregistered)
            {
                throw new DomainException(PartyDomainErrors.GstinInvalid, $"A party with registration type {details.RegistrationType} has no GSTIN.");
            }

            pan ??= GstinValidator.Pan(gstin);
            if (pan != GstinValidator.Pan(gstin))
            {
                throw new DomainException(PartyDomainErrors.PanMismatch, "The PAN must equal characters 3-12 of the GSTIN.");
            }

            state ??= GstinValidator.StateCode(gstin);
            if (state != GstinValidator.StateCode(gstin))
            {
                throw new DomainException(PartyDomainErrors.StateMismatch, "The state must equal the first two digits of the GSTIN.");
            }
        }

        if (pan is not null && !PanValidator.IsValid(pan))
        {
            throw new DomainException(PartyDomainErrors.PanInvalid, "The PAN must be five letters, four digits and one letter.");
        }

        // Unregistered parties also need a state, but that is a form rule (application validator): migrated 2B parties
        // without a GSTIN have no state yet and must still be importable.
        if (state is null && RegistrationTypes.NeedsGstin(details.RegistrationType))
        {
            throw new DomainException(PartyDomainErrors.StateRequired, "Choose the party's state (place of supply).");
        }

        if (state is { Length: > StateCodeMaxLength })
        {
            throw new DomainException(PartyDomainErrors.StateMismatch, "The state code is too long.");
        }

        return (gstin, pan, state);
    }

    private void EnsureWalkInRules()
    {
        if (!IsWalkIn)
        {
            return;
        }

        if (PartyType != PartyTypes.Customer || Gstin is not null || RegistrationType != RegistrationTypes.Consumer
            || Terms.CreditLimit is not 0m || Terms.DefaultPaymentMode == PaymentModes.Credit)
        {
            throw new DomainException(PartyDomainErrors.WalkInRule, "A walk-in customer is a Consumer customer without GSTIN, credit limit 0 and no Credit payment mode.");
        }
    }

    private Guid? DefaultOf(string kind) => controlAccounts.Find(a => a.ControlKind == kind && a.IsDefault)?.LedgerAccountId;

    private void ReplaceControlAccounts(string controlKind, Guid? defaultAccount, IReadOnlyList<Guid>? wanted)
    {
        var list = new List<Guid>();
        var side = controlKind == PartyControlKinds.Receivable ? PartyTypes.IsCustomer(PartyType) : PartyTypes.IsSupplier(PartyType);
        if (defaultAccount is { } first)
        {
            var extra = wanted ?? [];
            if (extra.Any(id => id == Guid.Empty) || extra.Count != extra.Distinct().Count())
            {
                throw new DomainException(PartyDomainErrors.ControlAccountDuplicate, $"Each {controlKind.ToLowerInvariant()} account may be assigned only once per party.");
            }

            list.Add(first);
            list.AddRange(extra.Where(id => id != first));
            if (list.Count > MaxControlAccountsPerKind)
            {
                throw new DomainException(PartyDomainErrors.ControlAccountDuplicate, $"A party may hold at most {MaxControlAccountsPerKind} {controlKind.ToLowerInvariant()} accounts.");
            }
        }
        else if (side)
        {
            throw new DomainException(PartyDomainErrors.ControlAccountInvalid,
                controlKind == PartyControlKinds.Receivable ? "Customers need a default receivable account." : "Suppliers need a default payable account.");
        }

        controlAccounts.RemoveAll(a => a.ControlKind == controlKind && !list.Contains(a.LedgerAccountId));
        for (var i = 0; i < list.Count; i++)
        {
            if (controlAccounts.Find(a => a.ControlKind == controlKind && a.LedgerAccountId == list[i]) is { } existing)
            {
                existing.Place(i, i == 0);
            }
            else
            {
                controlAccounts.Add(new PartyControlAccount(Id, controlKind, list[i], i, i == 0));
            }
        }
    }

    private void ReplaceContacts(IReadOnlyList<PartyContactDetails> wanted)
    {
        if (wanted.Count > MaxContacts || wanted.Count(c => c.IsPrimary) > 1 || wanted.Any(c => string.IsNullOrWhiteSpace(c.Name)))
        {
            throw new DomainException(PartyDomainErrors.ContactInvalid, $"At most {MaxContacts} contacts, each with a name, and at most one primary contact.");
        }

        contacts.Clear();
        for (var i = 0; i < wanted.Count; i++)
        {
            contacts.Add(new PartyContact(Id, wanted[i], i));
        }
    }

    private void ReplaceBranches(IReadOnlyList<Guid> unitIds)
    {
        var wanted = unitIds.Where(id => id != Guid.Empty).Distinct().ToList();
        branchAccess.RemoveAll(b => !wanted.Contains(b.UnitId));
        foreach (var unit in wanted.Where(u => branchAccess.All(b => b.UnitId != u)))
        {
            branchAccess.Add(new PartyBranchAccess(Id, unit));
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Payment terms of a party (PartyMaster.md §1.4).</summary>
public sealed class PartyTerms
{
    private PartyTerms()
    {
    }

    internal PartyTerms(Guid partyId) => PartyId = partyId;

    public Guid PartyId { get; private set; }

    public int CreditDays { get; private set; }

    public decimal? CreditLimit { get; private set; }

    public string? DefaultPaymentMode { get; private set; }

    public decimal? EarlyDiscountPercent { get; private set; }

    public int? EarlyDiscountDays { get; private set; }

    public uint RowVersion { get; private set; }

    internal void Update(PartyTermsDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (details.CreditDays is < 0 or > Party.MaxCreditDays || details.CreditLimit is < 0
            || (details.DefaultPaymentMode is { } mode && !PaymentModes.All.Contains(mode))
            || (details.EarlyDiscountPercent is null) != (details.EarlyDiscountDays is null)
            || details.EarlyDiscountPercent is <= 0 or > 100 || details.EarlyDiscountDays is < 1 or > 365)
        {
            throw new DomainException(PartyDomainErrors.TermsInvalid,
                "Credit days 0-3650, credit limit 0 or more, a known payment mode, and an early discount of 0-100 % with 1-365 days (both or neither).");
        }

        CreditDays = details.CreditDays;
        CreditLimit = details.CreditLimit is { } limit ? decimal.Round(limit, 4) : null;
        DefaultPaymentMode = details.DefaultPaymentMode;
        EarlyDiscountPercent = details.EarlyDiscountPercent is { } percent ? decimal.Round(percent, 4) : null;
        EarlyDiscountDays = details.EarlyDiscountDays;
    }
}

/// <summary>One receivable or payable account of a party; one default per kind.</summary>
public sealed class PartyControlAccount
{
    private PartyControlAccount()
    {
    }

    internal PartyControlAccount(Guid partyId, string controlKind, Guid ledgerAccountId, int sortOrder, bool isDefault)
    {
        Id = Guid.CreateVersion7();
        PartyId = partyId;
        ControlKind = controlKind;
        LedgerAccountId = ledgerAccountId;
        SortOrder = sortOrder;
        IsDefault = isDefault;
    }

    public Guid Id { get; private set; }

    public Guid PartyId { get; private set; }

    public string ControlKind { get; private set; } = string.Empty;

    public Guid LedgerAccountId { get; private set; }

    public bool IsDefault { get; private set; }

    public int SortOrder { get; private set; }

    internal void Place(int sortOrder, bool isDefault)
    {
        SortOrder = sortOrder;
        IsDefault = isDefault;
    }
}

/// <summary>Link of a party to one of its addresses (one address per type).</summary>
public sealed class PartyAddress
{
    private PartyAddress()
    {
    }

    internal PartyAddress(Guid partyId, string addressTypeCode, Address address)
    {
        Id = Guid.CreateVersion7();
        PartyId = partyId;
        AddressTypeCode = addressTypeCode;
        Address = address;
        AddressId = address.Id;
    }

    public Guid Id { get; private set; }

    public Guid PartyId { get; private set; }

    public string AddressTypeCode { get; private set; } = string.Empty;

    public Guid AddressId { get; private set; }

    public Address Address { get; private set; } = null!;
}

/// <summary>A contact person of a party.</summary>
public sealed class PartyContact
{
    public const int NameMaxLength = 200;
    public const int RoleMaxLength = 100;

    private PartyContact()
    {
    }

    internal PartyContact(Guid partyId, PartyContactDetails details, int sortOrder)
    {
        Id = Guid.CreateVersion7();
        PartyId = partyId;
        Name = details.Name.Trim();
        Role = string.IsNullOrWhiteSpace(details.Role) ? null : details.Role.Trim();
        Mobile = string.IsNullOrWhiteSpace(details.Mobile) ? null : details.Mobile.Trim();
        Email = string.IsNullOrWhiteSpace(details.Email) ? null : details.Email.Trim();
        IsPrimary = details.IsPrimary;
        SortOrder = sortOrder;
    }

    public Guid Id { get; private set; }

    public Guid PartyId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Role { get; private set; }

    public string? Mobile { get; private set; }

    public string? Email { get; private set; }

    public bool IsPrimary { get; private set; }

    public int SortOrder { get; private set; }
}

/// <summary>A branch the party is restricted to (no rows = every branch, PartyMaster.md §1.6).</summary>
public sealed class PartyBranchAccess
{
    private PartyBranchAccess()
    {
    }

    internal PartyBranchAccess(Guid partyId, Guid unitId)
    {
        PartyId = partyId;
        UnitId = unitId;
    }

    public Guid PartyId { get; private set; }

    public Guid UnitId { get; private set; }
}
