using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Party.Application.Organizations;
using Nexora.Party.Domain.Kyc;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Parties;

public sealed record SearchParties(PartyCriteria Criteria, int PageNumber, int PageSize);

public sealed record ExportParties(PartyCriteria Criteria);

public sealed record GetParty(Guid Id);

/// <summary>Full GSTIN / PAN / other tax id (<c>parties.taxid.reveal</c>, audited <c>Security</c>).</summary>
public sealed record GetPartyTaxDetails(Guid Id);

public sealed record GetPartyUsage(Guid Id);

/// <summary>Options of the party form: control accounts, address types, KYC types, tax regions.</summary>
public sealed record GetPartyFormOptions;

public sealed record AccountOptionDto(Guid Id, string Code, string Name, string ControlKind);

public sealed record KycTypeDto(Guid Id, string Code, string Name, string NumberPattern, bool StoreFullNumber);

public sealed record TaxRegionDto(string Code, string Name, string IntraStateComponent);

public sealed record PartyFormOptionsDto(
    IReadOnlyList<AccountOptionDto> ControlAccounts,
    IReadOnlyList<AddressTypeDto> AddressTypes,
    IReadOnlyList<KycTypeDto> KycTypes,
    IReadOnlyList<TaxRegionDto> TaxRegions,
    string CodeMode);

public sealed class SearchPartiesValidator : AbstractValidator<SearchParties>
{
    public SearchPartiesValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new PartyCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportPartiesValidator : AbstractValidator<ExportParties>
{
    public ExportPartiesValidator() => RuleFor(q => q.Criteria).NotNull().SetValidator(new PartyCriteriaValidator());
}

/// <summary>Party DTOs (tax ids masked).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyReader(IPartyRepository repository, PartyRules rules)
{
    public async Task<PartyDto> ReadAsync(PartyEntity party, CancellationToken cancellationToken)
    {
        var types = (await repository.ListAddressTypesAsync(cancellationToken)).ToDictionary(t => t.Code, t => t.SortOrder);
        var addresses = party.Addresses.OrderBy(a => types.GetValueOrDefault(a.AddressTypeCode, int.MaxValue)).Select(PartyAddressDto.From).ToList();
        var terms = party.Terms;
        return new PartyDto(party.Id, party.Code, party.Name, party.DisplayName, party.PartyType, party.SupplierType, party.Category, party.IsWalkIn, party.WalkInUnitId,
            party.Email, party.Mobile, party.Notes, party.RegistrationType, SensitiveValues.Mask(party.Gstin), SensitiveValues.Mask(party.Pan), party.StateCode,
            SensitiveValues.Mask(party.OtherTaxId), party.Gstin is not null,
            new PartyTermsDto(terms.CreditDays, terms.CreditLimit, terms.DefaultPaymentMode, terms.EarlyDiscountPercent, terms.EarlyDiscountDays),
            party.DefaultReceivableAccountId, party.DefaultPayableAccountId, party.ControlAccountsOf(PartyControlKinds.Receivable), party.ControlAccountsOf(PartyControlKinds.Payable),
            addresses, party.Contacts.OrderBy(c => c.SortOrder).Select(c => new PartyContactDto(c.Name, c.Role, c.Mobile, c.Email, c.IsPrimary)).ToList(),
            party.BranchUnitIds, party.Active, party.SnapshotVersion, party.RowVersion, await rules.WarningsAsync(party, cancellationToken));
    }

    public static PartyListItemDto ListItem(PartyEntity p) =>
        new(p.Id, p.Code, p.Name, p.DisplayName, p.PartyType, p.SupplierType, p.Category, p.IsWalkIn, p.RegistrationType, p.StateCode, SensitiveValues.Mask(p.Gstin), p.Mobile,
            p.Terms.CreditDays, p.Active, p.RowVersion);
}

/// <summary>The list request with the sides the user may view.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyListAccess(IPermissionGuard permissions, IPermissionProbe probe)
{
    /// <summary>
    /// The side to filter on: the requested side when the user holds its permission (403 otherwise); without a requested
    /// side, every side the user may see (403 when none).
    /// </summary>
    public async Task<string?> SideAsync(string? requested, string action, CancellationToken cancellationToken)
    {
        if (requested is not null)
        {
            await permissions.EnsureAsync(PartyPermissions.For(requested, action), cancellationToken);
            return requested;
        }

        var customer = await probe.HasAsync(PartyPermissions.For(PartyTypes.Customer, action), cancellationToken);
        var supplier = await probe.HasAsync(PartyPermissions.For(PartyTypes.Supplier, action), cancellationToken);
        if (customer && supplier)
        {
            return null;
        }

        if (!customer && !supplier)
        {
            await permissions.EnsureAsync(PartyPermissions.For(PartyTypes.Customer, action), cancellationToken);
        }

        return customer ? PartyTypes.Customer : PartyTypes.Supplier;
    }

    public static PartySearch Search(Guid organizationId, PartyCriteria criteria, string? side, IReadOnlyList<Guid>? units, int pageNumber, int pageSize) =>
        new(organizationId, criteria.Search?.Trim(), side, criteria.SupplierType, criteria.Category?.Trim(), criteria.Active, criteria.SortBy,
            SortDirections.IsDescending(criteria.SortDirection, false), pageNumber, pageSize, units);
}

public static class SearchPartiesHandler
{
    public static async Task<PagedResult<PartyListItemDto>> Handle(SearchParties query, CompanyGuard guard, PartyListAccess access, PartyRules rules, CancellationToken cancellationToken)
    {
        var side = await access.SideAsync(query.Criteria.Type, "view", cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await rules.Repository.SearchAsync(PartyListAccess.Search(company.Id, query.Criteria, side, rules.VisibleUnits, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<PartyListItemDto>(page.Items.Select(PartyReader.ListItem).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

/// <summary>Export of the party list (tax ids masked), up to <c>Export:MaxRows</c>; audited.</summary>
public static class ExportPartiesHandler
{
    public static async Task<ExportResult<PartyListItemDto>> Handle(
        ExportParties query, CompanyGuard guard, PartyListAccess access, PartyRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        // A list containing both types needs both export permissions (PartyMaster.md §1.1 step 6).
        var side = await access.SideAsync(query.Criteria.Type, "export", cancellationToken);
        if (side is null)
        {
            await rules.EnsureAsync("export", cancellationToken, PartyTypes.Both);
        }

        var company = await guard.RequireCompanyAsync(cancellationToken);
        var maxRows = options.Value.MaxRows;
        var page = await rules.Repository.SearchAsync(PartyListAccess.Search(company.Id, query.Criteria, side, rules.VisibleUnits, 1, maxRows), cancellationToken);
        var rows = new PagedResult<PartyListItemDto>(page.Items.Select(PartyReader.ListItem).ToList(), 1, maxRows, page.TotalCount);
        var result = ExportResult<PartyListItemDto>.FromPage(rows, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.MasterData, "parties.party.exported", "Party", result, query.Criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetPartyHandler
{
    public static async Task<PartyDto> Handle(GetParty query, CompanyGuard guard, PartyRules rules, PartyReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, query.Id, cancellationToken);
        await rules.EnsureAsync("view", cancellationToken, party.PartyType);
        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class GetPartyTaxDetailsHandler
{
    public static async Task<PartyTaxDetailsDto> Handle(
        GetPartyTaxDetails query, CompanyGuard guard, PartyRules rules, IPermissionGuard permissions, IAuditPublisher audit, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        await permissions.EnsureAsync(PartyPermissions.TaxIdReveal, cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, query.Id, cancellationToken);
        await rules.EnsureAsync("view", cancellationToken, party.PartyType);
        await audit.RecordAsync(PartyRules.Audit("parties.taxid.revealed", party, $"Tax details of party {party.Code} revealed.", null,
            new Dictionary<string, object?> { ["fields"] = "gstin,pan,otherTaxId" }, AuditCategories.Security), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PartyTaxDetailsDto(party.Id, party.RegistrationType, party.Gstin, party.Pan, party.StateCode, party.OtherTaxId);
    }
}

public static class GetPartyUsageHandler
{
    public static async Task<PartyUsageDto> Handle(GetPartyUsage query, CompanyGuard guard, PartyRules rules, IPartyUsage usage, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, query.Id, cancellationToken);
        await rules.EnsureAsync("view", cancellationToken, party.PartyType);
        var facts = await usage.GetAsync(company.Id, party.Id, cancellationToken);
        return new PartyUsageDto(party.Id, facts.Used, facts.UsedAsCustomer, facts.UsedAsSupplier);
    }
}

public static class GetPartyFormOptionsHandler
{
    public static async Task<PartyFormOptionsDto> Handle(
        GetPartyFormOptions query, CompanyGuard guard, PartyListAccess access, IChartLookup chart, ITaxRegions regions, IPartyRepository repository, IKycRepository kyc,
        PartyRules rules, CancellationToken cancellationToken)
    {
        _ = await access.SideAsync(null, "view", cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var accounts = await chart.GetControlAccountsAsync(company.Id, cancellationToken);
        var types = await repository.ListAddressTypesAsync(cancellationToken);
        var kycTypes = await kyc.ListTypesAsync(cancellationToken);
        var settings = await rules.SettingsAsync(company.Id, cancellationToken);
        return new PartyFormOptionsDto(
            accounts.Select(a => new AccountOptionDto(a.Id, a.Code, a.Name, a.ControlKind!)).ToList(),
            types.Where(t => t.Active && t.AppliesToOwner(Nexora.BuildingBlocks.Domain.Addresses.AddressOwnerKinds.Party)).OrderBy(t => t.SortOrder)
                .Select(t => new AddressTypeDto(t.Code, t.Name, t.SortOrder)).ToList(),
            kycTypes.Where(t => t.Active).OrderBy(t => t.Code, StringComparer.Ordinal).Select(KycTypes.ToDto).ToList(),
            (await regions.GetAsync(cancellationToken)).Where(r => r.Active).OrderBy(r => r.Code, StringComparer.Ordinal)
                .Select(r => new TaxRegionDto(r.Code, r.Name, r.IntraStateComponent)).ToList(),
            settings.CodeMode);
    }
}

internal static class KycTypes
{
    public static KycTypeDto ToDto(KycDocumentType t) => new(t.Id, t.Code, t.Name, t.NumberPattern, t.StoreFullNumber);
}
