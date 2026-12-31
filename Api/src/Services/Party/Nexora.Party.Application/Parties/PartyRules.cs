using System.Globalization;
using System.Text.Json;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Parties;
using Nexora.Party.Application.Migration;
using Nexora.Party.Domain.Organizations;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Parties;

/// <summary>Checks and mappings shared by the party use cases.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyRules(
    IPartyRepository repository, IChartLookup chart, ITaxRegions regions, IPartySettings settings, IPermissionGuard permissions, IDataScope dataScope,
    Organizations.PartyOrganizationResolver organizations,
    PartyMasterOwnership ownership)
{
    public IPartyRepository Repository => repository;

    /// <summary>Units the user may see, or null when the user is not limited to units (no branch filter).</summary>
    public IReadOnlyList<Guid>? VisibleUnits => dataScope.Current is { AllUnits: false } scope ? scope.UnitIds : null;

    /// <summary>A party of the company the user may see (branch restriction); otherwise 404 (never revealing that it exists).</summary>
    public async Task<PartyEntity> RequireVisibleAsync(Guid organizationId, Guid id, CancellationToken cancellationToken)
    {
        var party = await repository.GetAsync(organizationId, id, cancellationToken);
        return party is not null && (VisibleUnits is not { } units || party.VisibleTo(units)) ? party : throw new NotFoundException("Party", id);
    }

    /// <summary>The permission of <paramref name="action"/> for every side of the party types (both for <c>Both</c>).</summary>
    public async Task EnsureAsync(string action, CancellationToken cancellationToken, params string[] partyTypes)
    {
        foreach (var side in partyTypes.SelectMany(PartyPermissions.Sides).Distinct())
        {
            await permissions.EnsureAsync(PartyPermissions.For(side, action), cancellationToken);
        }
    }

    /// <summary>Writes are accepted only once the company's parties are owned by this service (§2.3).</summary>
    public Task EnsureOwnedAsync(Guid organizationId, CancellationToken cancellationToken) => ownership.EnsureOwnedAsync(organizationId, cancellationToken);

    public Task<PartySettings> SettingsAsync(Guid organizationId, CancellationToken cancellationToken) => settings.GetAsync(organizationId, cancellationToken);

    /// <summary>The typed code (checked for uniqueness) or, in <c>Auto</c> mode, a generated one (K4, DB-2).</summary>
    public async Task<string> ResolveCodeAsync(Guid organizationId, string? typed, string partyType, PartySettings values, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(typed))
        {
            await EnsureUniqueCodeAsync(organizationId, typed.Trim(), null, cancellationToken);
            return typed.Trim();
        }

        if (values.CodeMode != "Auto")
        {
            throw PartyErrors.Invalid(PartyErrors.CodeRequired, "code", "Type the party code (parties.code.mode is Manual).");
        }

        var key = PartyTypes.IsCustomer(partyType) ? PartyTypes.Customer : PartyTypes.Supplier;
        var format = key == PartyTypes.Customer ? values.CustomerFormat : values.SupplierFormat;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = Nexora.BuildingBlocks.Application.Numbering.CodeFormat.Render(format, await repository.NextCodeValueAsync(organizationId, key, cancellationToken));
            if (!PartyCodes.IsValid(code))
            {
                throw PartyErrors.Invalid(PartyErrors.CodeInvalid, "code", $"The code format '{format}' does not give a valid code; correct the setting or type the code.");
            }

            if (!await repository.CodeExistsAsync(organizationId, code, null, cancellationToken))
            {
                return code;
            }
        }

        throw new ConflictException(PartyErrors.CodeDuplicate, "No free party code was found; type the code.");
    }

    public async Task EnsureUniqueCodeAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await repository.CodeExistsAsync(organizationId, code, exceptId, cancellationToken))
        {
            throw new ConflictException(PartyErrors.CodeDuplicate, $"The party code '{code}' is already used in this company (codes are compared ignoring case).");
        }
    }

    /// <summary>
    /// GST checks that need other rows or services: the state is an active tax region (Accounting Configuration), a GSTIN is
    /// unique among active parties, and registered parties have one when the setting requires it.
    /// </summary>
    public async Task EnsureTaxDetailsAsync(Guid organizationId, PartyEntity party, PartySettings values, CancellationToken cancellationToken)
    {
        if (values.GstinRequired && RegistrationTypes.NeedsGstin(party.RegistrationType) && party.Gstin is null)
        {
            throw PartyErrors.Invalid(PartyDomainErrors.GstinRequired, "gstin", "Registered and composition parties need a GSTIN.");
        }

        if (party.StateCode is { } state)
        {
            var known = await regions.GetAsync(cancellationToken);
            if (!known.Any(r => r.Active && r.Code == state))
            {
                throw PartyErrors.Invalid(PartyErrors.StateMismatch, party.Gstin is null ? "stateCode" : "gstin",
                    $"'{state}' is not an active GST state code in the tax regions.");
            }
        }

        if (party.Active && party.Gstin is { } gstin && await repository.ActiveGstinExistsAsync(organizationId, gstin, party.Id, cancellationToken))
        {
            throw new ConflictException(PartyErrors.GstinDuplicate, "Another active party of this company has the same GSTIN.");
        }
    }

    /// <summary>Control accounts must be active, posting-allowed accounts with the right control kind (<c>AccountLookup</c>).</summary>
    public async Task EnsureControlAccountsAsync(Guid organizationId, PartyEntity party, CancellationToken cancellationToken)
    {
        var wanted = party.ControlAccounts.Select(a => (a.LedgerAccountId, a.ControlKind)).ToList();
        var facts = await chart.GetAccountsAsync(organizationId, wanted.Select(w => w.LedgerAccountId).Distinct().ToList(), cancellationToken);
        foreach (var (id, kind) in wanted)
        {
            if (facts.GetValueOrDefault(id) is not { Found: true, Active: true, IsPostingAllowed: true } account || account.ControlKind != kind)
            {
                throw PartyErrors.Invalid(PartyErrors.ControlAccountInvalid, kind == PartyControlKinds.Receivable ? "receivableAccountId" : "payableAccountId",
                    $"The {kind.ToLowerInvariant()} account must be an active, posting-allowed ledger account with control kind {kind}.");
            }
        }
    }

    /// <summary>Applies the address list; type codes must be active address types for parties.</summary>
    public async Task ApplyAddressesAsync(PartyEntity party, IReadOnlyList<AddressInput>? inputs, CancellationToken cancellationToken)
    {
        var list = inputs ?? [];
        var allowed = (await repository.ListAddressTypesAsync(cancellationToken))
            .Where(t => t.Active && t.AppliesToOwner(AddressOwnerKinds.Party)).Select(t => t.Code)
            .Concat(party.Addresses.Select(a => a.AddressTypeCode)).ToHashSet(StringComparer.Ordinal);
        if (list.Select(i => i.AddressTypeCode.Trim().ToUpperInvariant()).FirstOrDefault(code => !allowed.Contains(code)) is { } unknown)
        {
            throw PartyErrors.Invalid("address.type_unknown", "addresses", $"'{unknown}' is not an address type for parties.");
        }

        repository.RemoveAddresses(party.ReplaceAddresses(list.Select(i => new PartyAddressInput(i.AddressTypeCode, i.ToDetails())).ToList()));
    }

    /// <summary>
    /// Branch restriction rows must name units of the company (PartyMaster.md §1.6); unknown units are read from User
    /// Administration once (projection back-fill, so the foreign key holds).
    /// </summary>
    public async Task EnsureBranchesAsync(PartyOrganization company, PartyEntity party, CancellationToken cancellationToken)
    {
        foreach (var unitId in party.BranchUnitIds)
        {
            var unit = await organizations.FindAsync(unitId, cancellationToken);
            if (unit is null || !company.Contains(unit.Path))
            {
                throw PartyErrors.Invalid("party.branch_invalid", "branchUnitIds", "Every restricted branch must be a unit of the active company.");
            }
        }
    }

    /// <summary>Warnings that do not refuse the change (PartyMaster.md §1.3: billing address state differs from the tax state).</summary>
    public async Task<IReadOnlyList<string>> WarningsAsync(PartyEntity party, CancellationToken cancellationToken)
    {
        if (party.StateCode is not { } state || party.BillingAddress?.Address.Region is not { } region)
        {
            return [];
        }

        var regionName = (await regions.GetAsync(cancellationToken)).FirstOrDefault(r => r.Code == state)?.Name;
        return string.Equals(region, state, StringComparison.OrdinalIgnoreCase) || string.Equals(region, regionName, StringComparison.OrdinalIgnoreCase)
            ? []
            : ["party.address_state_differs"];
    }

    public static AuditEntry Audit(string action, PartyEntity party, string summary, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current,
        string category = AuditCategories.MasterData) => new()
    {
        Category = category,
        Action = action,
        Summary = summary,
        EntityType = "Party",
        EntityId = party.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    /// <summary>Audit values of a party (tax ids masked, never the full value).</summary>
    public static Dictionary<string, object?> Snapshot(PartyEntity party) => new()
    {
        ["code"] = party.Code,
        ["name"] = party.Name,
        ["displayName"] = party.DisplayName,
        ["partyType"] = party.PartyType,
        ["supplierType"] = party.SupplierType,
        ["category"] = party.Category,
        ["email"] = party.Email,
        ["mobile"] = party.Mobile,
        ["notes"] = party.Notes,
        ["registrationType"] = party.RegistrationType,
        ["gstin"] = SensitiveValues.Mask(party.Gstin),
        ["pan"] = SensitiveValues.Mask(party.Pan),
        ["stateCode"] = party.StateCode,
        ["otherTaxId"] = SensitiveValues.Mask(party.OtherTaxId),
        ["creditDays"] = party.Terms.CreditDays,
        ["creditLimit"] = party.Terms.CreditLimit?.ToString(CultureInfo.InvariantCulture),
        ["defaultPaymentMode"] = party.Terms.DefaultPaymentMode,
        ["earlyDiscount"] = party.Terms.EarlyDiscountPercent is { } p ? $"{p.ToString(CultureInfo.InvariantCulture)}%/{party.Terms.EarlyDiscountDays}d" : null,
        ["receivableAccountIds"] = JoinIds(party.ControlAccountsOf(PartyControlKinds.Receivable)),
        ["payableAccountIds"] = JoinIds(party.ControlAccountsOf(PartyControlKinds.Payable)),
        ["addresses"] = party.Addresses.Count == 0 ? null : JsonSerializer.Serialize(party.Addresses.OrderBy(a => a.AddressTypeCode, StringComparer.Ordinal)
            .Select(a => new { type = a.AddressTypeCode, a.Address.Line1, a.Address.Line2, a.Address.City, a.Address.Region, a.Address.PostalCode, a.Address.CountryCode })),
        ["contacts"] = party.Contacts.Count == 0 ? null : JsonSerializer.Serialize(party.Contacts.OrderBy(c => c.SortOrder).Select(c => new { c.Name, c.Role, c.Mobile, c.Email, c.IsPrimary })),
        ["branchUnitIds"] = JoinIds(party.BranchUnitIds),
        ["active"] = party.Active,
    };

    /// <summary>The full state for the Engine projection (no tax-id values).</summary>
    public static PartySnapshotV1 SnapshotEvent(PartyEntity party) =>
        new(party.Id, party.SnapshotVersion, party.Code, party.Name, party.DisplayName, party.PartyType, party.SupplierType, party.Category, party.IsWalkIn,
            party.WalkInUnitId, party.RegistrationType, party.StateCode, party.Gstin is not null, party.Terms.CreditDays, party.Terms.CreditLimit,
            party.ControlAccountsOf(PartyControlKinds.Receivable), party.ControlAccountsOf(PartyControlKinds.Payable), party.DefaultReceivableAccountId,
            party.DefaultPayableAccountId, party.BranchUnitIds, party.Active)
        {
            OrganizationId = party.OrganizationId,
        };

    /// <summary>The Phase 2B creation contract (Reporting keeps consuming it, Phase4_C1_Task_Plan.md F5).</summary>
    public static PartyCreatedV1 CreatedEvent(PartyEntity party) =>
        new(party.Id, party.Code, party.Name, party.PartyType, party.Category, party.DefaultReceivableAccountId, party.DefaultPayableAccountId) { OrganizationId = party.OrganizationId };

    private static string? JoinIds(IReadOnlyList<Guid> ids) => ids.Count == 0 ? null : string.Join(",", ids);
}
