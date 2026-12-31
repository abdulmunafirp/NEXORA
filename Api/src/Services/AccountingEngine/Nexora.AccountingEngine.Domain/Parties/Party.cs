using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.AccountingEngine.Domain.Parties;

/// <summary>Party types (ReceivablesPayables.md §1.1).</summary>
public static class PartyTypes
{
    public const string Customer = "Customer";
    public const string Supplier = "Supplier";
    public const string Both = "Both";

    public static IReadOnlyList<string> All { get; } = [Customer, Supplier, Both];

    public static bool IsCustomer(string type) => type is Customer or Both;

    public static bool IsSupplier(string type) => type is Supplier or Both;
}

/// <summary>Editable fields of a party.</summary>
public sealed record PartyDetails(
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
    IReadOnlyList<Guid>? ReceivableAccountIds = null,
    IReadOnlyList<Guid>? PayableAccountIds = null);

/// <summary>An address wanted for one address type of a party (create / update input).</summary>
public sealed record PartyAddressInput(string AddressTypeCode, AddressDetails Details);

/// <summary>
/// A customer, supplier or both of one company (P2B-Q1): lightweight until the Phase 4 masters import it. Company-level
/// (not branch-scoped). Rules that need other rows or services (unique code, control accounts) are checked by the use
/// cases; this entity keeps its own invariants.
/// </summary>
public sealed class Party : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;
    public const int CategoryMaxLength = 30;
    public const int TaxIdMaxLength = 50;
    public const int EmailMaxLength = 256;
    public const int PhoneMaxLength = 30;
    public const int MaxCreditDays = 3650;

    /// <summary>Most receivable (or payable) accounts one party may hold.</summary>
    public const int MaxControlAccountsPerKind = 20;

    private readonly List<PartyAddress> addresses = [];
    private readonly List<PartyControlAccount> controlAccounts = [];

    private Party()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string PartyType { get; private set; } = PartyTypes.Customer;

    public string? Category { get; private set; }

    public string? TaxId { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public int CreditDays { get; private set; }

    public Guid? ReceivableAccountId { get; private set; }

    public Guid? PayableAccountId { get; private set; }

    public bool Active { get; private set; }

    /// <summary>
    /// Supplier sub-type from the Party service (Phase 4 C1: <c>Trade</c>, <c>BullionDealer</c>, <c>JobWorker</c>, <c>Service</c>);
    /// null for customers and for Phase 2B parties of a company that is not migrated.
    /// </summary>
    public string? SupplierType { get; private set; }

    /// <summary>Highest applied <c>PartySnapshotV1</c> version (0 = written by Phase 2B or not projected yet).</summary>
    public long SnapshotVersion { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyCollection<PartyAddress> Addresses => addresses;

    /// <summary>
    /// Every receivable / payable account assigned to the party (the default included). The default of each kind stays in
    /// <see cref="ReceivableAccountId"/> / <see cref="PayableAccountId"/>, which posting, events and reports keep using.
    /// </summary>
    public IReadOnlyCollection<PartyControlAccount> ControlAccounts => controlAccounts;

    public static Party Create(Guid organizationId, PartyDetails details)
    {
        var party = new Party { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        party.Update(details);
        return party;
    }

    /// <summary>Replaces every editable field (the use case decides whether the code may change).</summary>
    public void Update(PartyDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!PartyTypes.All.Contains(details.PartyType))
        {
            throw new DomainException("party.type_invalid", $"Party type must be one of {string.Join(", ", PartyTypes.All)}.");
        }

        if ((PartyTypes.IsCustomer(details.PartyType) && details.ReceivableAccountId is null) || (PartyTypes.IsSupplier(details.PartyType) && details.PayableAccountId is null))
        {
            throw new DomainException("party.control_account_invalid", "Customers need a receivable account and suppliers a payable account.");
        }

        Code = details.Code.Trim();
        Name = details.Name.Trim();
        PartyType = details.PartyType;
        Category = Clean(details.Category);
        TaxId = Clean(details.TaxId);
        Email = Clean(details.Email);
        Phone = Clean(details.Phone);
        CreditDays = Math.Clamp(details.CreditDays, 0, MaxCreditDays);
        ReceivableAccountId = PartyTypes.IsCustomer(details.PartyType) ? details.ReceivableAccountId : null;
        PayableAccountId = PartyTypes.IsSupplier(details.PartyType) ? details.PayableAccountId : null;
        ReplaceControlAccounts(PartyControlKinds.Receivable, ReceivableAccountId, details.ReceivableAccountIds);
        ReplaceControlAccounts(PartyControlKinds.Payable, PayableAccountId, details.PayableAccountIds);
    }

    /// <summary>The party's accounts of a control kind, the default first, then in the order they were entered.</summary>
    public IReadOnlyList<Guid> ControlAccountsOf(string controlKind) =>
        controlAccounts.Where(a => a.ControlKind == controlKind)
            .OrderBy(a => a.LedgerAccountId == ControlAccountFor(controlKind) ? 0 : 1).ThenBy(a => a.SortOrder)
            .Select(a => a.LedgerAccountId).ToList();

    public void SetActive(bool active) => Active = active;

    /// <summary>
    /// A party first seen through the Party service projection (Phase4_Database_Design.md §4.1): same id as in the Party
    /// service, version 0 until <see cref="ApplySnapshot"/> runs.
    /// </summary>
    public static Party CreateProjection(Guid id, Guid organizationId) =>
        new() { Id = id, OrganizationId = organizationId, Active = true, SnapshotVersion = 0 };

    /// <summary>
    /// Applies a Party service snapshot when it is newer than the one applied (out-of-order and duplicate snapshots are
    /// ignored; returns false then). The tax id, e-mail and phone of the row stay frozen (DB-3): the Party service owns them.
    /// </summary>
    public bool ApplySnapshot(long version, PartyDetails details, string? supplierType, bool active)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (version <= SnapshotVersion)
        {
            return false;
        }

        var frozen = (TaxId, Email, Phone);
        Update(details with { TaxId = frozen.TaxId, Email = frozen.Email, Phone = frozen.Phone });
        SupplierType = PartyTypes.IsSupplier(details.PartyType) ? Clean(supplierType) : null;
        Active = active;
        SnapshotVersion = version;
        return true;
    }

    /// <summary>The party's default control account for a control kind (<c>Receivable</c> / <c>Payable</c>).</summary>
    public Guid? ControlAccountFor(string controlKind) => controlKind switch
    {
        "Receivable" => ReceivableAccountId,
        "Payable" => PayableAccountId,
        _ => null,
    };

    /// <summary>Whether the party may carry a line on a control account of the kind.</summary>
    public bool Accepts(string controlKind) => controlKind switch
    {
        "Receivable" => PartyTypes.IsCustomer(PartyType),
        "Payable" => PartyTypes.IsSupplier(PartyType),
        _ => false,
    };

    /// <summary>
    /// Replaces the address list (address type codes compared upper-case; each type at most once). Returns the address
    /// rows that are no longer used, for deletion.
    /// </summary>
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
            var existing = addresses.Find(l => l.AddressTypeCode == group.Key);
            if (existing is null)
            {
                addresses.Add(new PartyAddress(Id, group.Key, Address.Create(details)));
            }
            else
            {
                existing.Address.Update(details);
            }
        }

        return removed.Select(l => l.Address).ToList();
    }

    /// <summary>
    /// The account list of one kind: the default plus the additional accounts (duplicates refused, the default added when
    /// missing). A kind the party type does not use, or no default, leaves the list empty.
    /// </summary>
    private void ReplaceControlAccounts(string controlKind, Guid? defaultAccount, IReadOnlyList<Guid>? wanted)
    {
        var list = new List<Guid>();
        if (defaultAccount is { } first)
        {
            var extra = wanted ?? [];
            if (extra.Any(id => id == Guid.Empty) || extra.Count != extra.Distinct().Count())
            {
                throw new DomainException("party.control_account_duplicate", $"Each {controlKind.ToLowerInvariant()} account may be assigned only once per party.");
            }

            list.Add(first);
            list.AddRange(extra.Where(id => id != first));
            if (list.Count > MaxControlAccountsPerKind)
            {
                throw new DomainException("party.control_account_limit", $"A party may hold at most {MaxControlAccountsPerKind} {controlKind.ToLowerInvariant()} accounts.");
            }
        }
        else if (wanted is { Count: > 0 } && (controlKind == PartyControlKinds.Receivable ? PartyTypes.IsCustomer(PartyType) : PartyTypes.IsSupplier(PartyType)))
        {
            throw new DomainException("party.control_account_invalid", $"Choose the default {controlKind.ToLowerInvariant()} account.");
        }

        controlAccounts.RemoveAll(a => a.ControlKind == controlKind && !list.Contains(a.LedgerAccountId));
        for (var i = 0; i < list.Count; i++)
        {
            if (controlAccounts.Find(a => a.ControlKind == controlKind && a.LedgerAccountId == list[i]) is { } existing)
            {
                existing.MoveTo(i);
            }
            else
            {
                controlAccounts.Add(new PartyControlAccount(Id, controlKind, list[i], i));
            }
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The control kinds a party account can have.</summary>
public static class PartyControlKinds
{
    public const string Receivable = "Receivable";
    public const string Payable = "Payable";
}

/// <summary>
/// One receivable or payable account assigned to a party (table <c>party_control_accounts</c>); a party may hold several of
/// each kind, one of which is the default kept on the party row.
/// </summary>
public sealed class PartyControlAccount
{
    private PartyControlAccount()
    {
    }

    internal PartyControlAccount(Guid partyId, string controlKind, Guid ledgerAccountId, int sortOrder)
    {
        Id = Guid.CreateVersion7();
        PartyId = partyId;
        ControlKind = controlKind;
        LedgerAccountId = ledgerAccountId;
        SortOrder = sortOrder;
    }

    public Guid Id { get; private set; }

    public Guid PartyId { get; private set; }

    public string ControlKind { get; private set; } = string.Empty;

    public Guid LedgerAccountId { get; private set; }

    public int SortOrder { get; private set; }

    internal void MoveTo(int sortOrder) => SortOrder = sortOrder;
}

/// <summary>Link of a party to one of its addresses (table <c>party_addresses</c>); one address per type per party.</summary>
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
