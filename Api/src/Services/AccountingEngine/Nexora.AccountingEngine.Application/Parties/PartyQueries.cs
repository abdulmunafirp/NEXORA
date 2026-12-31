using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Filters and order shared by the party list and its export.</summary>
public sealed record PartyCriteria(string? Search = null, string? PartyType = null, string? Category = null, bool? Active = null, string? SortBy = null, string? SortDirection = null)
{
    public PartySearch ToSearch(Guid organizationId, int pageNumber, int pageSize) =>
        new(organizationId, Search?.Trim(), PartyType, Category?.Trim(), Active, SortBy, SortDirections.IsDescending(SortDirection, false), pageNumber, pageSize);

    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["search"] = Search, ["partyType"] = PartyType, ["category"] = Category, ["active"] = Active, ["sortBy"] = SortBy, ["sortDirection"] = SortDirection,
    };
}

public sealed record SearchParties(PartyCriteria Criteria, int PageNumber, int PageSize);

public sealed record ExportParties(PartyCriteria Criteria);

public sealed record GetParty(Guid Id);

/// <summary>The unmasked tax id of a party (separate endpoint under <c>accounts.party.edit</c>).</summary>
public sealed record GetPartyTaxId(Guid Id);

public sealed record ListPartyAddressTypes;

/// <summary>Open items of a party or of the company (oldest due first).</summary>
public sealed record SearchOpenItems(Guid? PartyId, Guid? LedgerAccountId, string? Status, string? Side, DateOnly? DueBefore, int PageNumber, int PageSize);

public sealed record GetPartyLedger(Guid Id, DateOnly? From, DateOnly? To, Guid? AccountId);

public sealed record VerifyOpenItems(Guid? AccountId);

/// <summary>The tax id answer.</summary>
public sealed record PartyTaxIdDto(Guid PartyId, string? TaxId);

public sealed class PartyCriteriaValidator : AbstractValidator<PartyCriteria>
{
    public PartyCriteriaValidator()
    {
        RuleFor(c => c.Search).ValidSearchText();
        RuleFor(c => c.PartyType).Must(t => t is null || PartyTypes.All.Contains(t)).WithErrorCode(PartyErrors.TypeInvalid)
            .WithMessage($"Party type must be one of {string.Join(", ", PartyTypes.All)}.");
        RuleFor(c => c.SortBy).ValidSortBy(PartySortFields.All);
        RuleFor(c => c.SortDirection).ValidSortDirection();
    }
}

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

public sealed class SearchOpenItemsValidator : AbstractValidator<SearchOpenItems>
{
    private static readonly string[] Statuses = ["open", OpenItemStatuses.Open, OpenItemStatuses.PartlyAllocated, OpenItemStatuses.Settled, OpenItemStatuses.Reversed];

    public SearchOpenItemsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || Statuses.Contains(s)).WithErrorCode("open_item.status_invalid")
            .WithMessage($"Status must be one of: {string.Join(", ", Statuses)}.");
        RuleFor(q => q.Side).Must(s => s is null or OpenItemSides.Debit or OpenItemSides.Credit).WithErrorCode("open_item.side_invalid").WithMessage("Side must be Dr or Cr.");
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class GetPartyLedgerValidator : AbstractValidator<GetPartyLedger>
{
    public GetPartyLedgerValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithErrorCode("ledger.range_invalid").WithMessage("'from' must not be after 'to'.");
}

/// <summary>Party DTOs with balance, usage and addresses (tax id masked).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyReader(IPartyRepository repository)
{
    public async Task<PartyDto> ReadAsync(Party party, CancellationToken cancellationToken)
    {
        var balance = (await repository.BalancesAsync(party.OrganizationId, [party.Id], cancellationToken)).GetValueOrDefault(party.Id) ?? new PartyBalance(0, 0);
        var types = (await repository.ListAddressTypesAsync(cancellationToken)).ToDictionary(t => t.Code, t => t.SortOrder);
        var addresses = party.Addresses.OrderBy(a => types.GetValueOrDefault(a.AddressTypeCode, int.MaxValue))
            .Select(a => new PartyAddressDto(a.AddressTypeCode, a.Address.Line1, a.Address.Line2, a.Address.City, a.Address.Region, a.Address.PostalCode, a.Address.CountryCode)).ToList();
        return new PartyDto(party.Id, party.Code, party.Name, party.PartyType, party.Category, SensitiveValues.Mask(party.TaxId), party.TaxId is not null, party.Email, party.Phone,
            party.CreditDays, party.ReceivableAccountId, party.PayableAccountId, party.ControlAccountsOf(PartyControlKinds.Receivable),
            party.ControlAccountsOf(PartyControlKinds.Payable), party.Active, balance.Balance, balance.OpenItemCount,
            await repository.IsUsedAsync(party.Id, cancellationToken), addresses, party.RowVersion);
    }

    public async Task<IReadOnlyList<PartyListItemDto>> ListItemsAsync(Guid organizationId, IReadOnlyList<Party> parties, CancellationToken cancellationToken)
    {
        var balances = await repository.BalancesAsync(organizationId, parties.Select(p => p.Id).ToList(), cancellationToken);
        return parties.Select(p =>
        {
            var b = balances.GetValueOrDefault(p.Id) ?? new PartyBalance(0, 0);
            return new PartyListItemDto(p.Id, p.Code, p.Name, p.PartyType, p.Category, SensitiveValues.Mask(p.TaxId), p.CreditDays, p.Active, b.Balance, b.OpenItemCount, p.RowVersion);
        }).ToList();
    }
}

public static class SearchPartiesHandler
{
    public static async Task<PagedResult<PartyListItemDto>> Handle(SearchParties query, FinancialEntityGuard guard, IPartyRepository repository, PartyReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await repository.SearchAsync(query.Criteria.ToSearch(company.Id, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<PartyListItemDto>(await reader.ListItemsAsync(company.Id, page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

/// <summary>Export of the party list (tax id always masked), up to <c>Export:MaxRows</c>; audited.</summary>
public static class ExportPartiesHandler
{
    public static async Task<ExportResult<PartyListItemDto>> Handle(
        ExportParties query, FinancialEntityGuard guard, IPartyRepository repository, PartyReader reader, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var maxRows = options.Value.MaxRows;
        var page = await repository.SearchAsync(query.Criteria.ToSearch(company.Id, 1, maxRows), cancellationToken);
        var rows = new PagedResult<PartyListItemDto>(await reader.ListItemsAsync(company.Id, page.Items, cancellationToken), 1, maxRows, page.TotalCount);
        var result = ExportResult<PartyListItemDto>.FromPage(rows, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.MasterData, "accounts.party.exported", "Party", result, query.Criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetPartyHandler
{
    public static async Task<PartyDto> Handle(GetParty query, FinancialEntityGuard guard, PartyRules rules, PartyReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await reader.ReadAsync(await rules.RequireAsync(company.Id, query.Id, cancellationToken), cancellationToken);
    }
}

/// <summary>Reveals the tax id to an editor; audited (category Security, no value in the record).</summary>
public static class GetPartyTaxIdHandler
{
    public static async Task<PartyTaxIdDto> Handle(GetPartyTaxId query, FinancialEntityGuard guard, PartyRules rules, PartyMasterGuard master, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        await master.EnsureEngineOwnsAsync(company.Id, cancellationToken);
        var party = await rules.RequireAsync(company.Id, query.Id, cancellationToken);
        await audit.RecordAsync(PartyRules.Audit("accounts.party.tax-id-viewed", party, $"Tax id of party {party.Code} viewed.", null, null) with { Category = AuditCategories.Security }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PartyTaxIdDto(party.Id, party.TaxId);
    }
}

public static class ListPartyAddressTypesHandler
{
    public static async Task<IReadOnlyList<AddressTypeDto>> Handle(ListPartyAddressTypes query, IPartyRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListAddressTypesAsync(cancellationToken)).Where(t => t.Active && t.AppliesToOwner(AddressOwnerKinds.Party))
            .OrderBy(t => t.SortOrder).Select(t => new AddressTypeDto(t.Code, t.Name, t.SortOrder)).ToList();
}

public static class SearchOpenItemsHandler
{
    public static async Task<PagedResult<OpenItemDto>> Handle(
        SearchOpenItems query, FinancialEntityGuard guard, IOpenItemRepository openItems, IPartyRepository parties, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        IReadOnlyList<string>? statuses = query.Status switch
        {
            null => null,
            "open" => [OpenItemStatuses.Open, OpenItemStatuses.PartlyAllocated],
            _ => [query.Status],
        };
        var page = await openItems.SearchAsync(new OpenItemSearch(company.Id, query.PartyId, query.LedgerAccountId, statuses, query.Side, query.DueBefore, query.PageNumber, query.PageSize), cancellationToken);
        var names = await parties.GetManyAsync(company.Id, page.Items.Select(i => i.PartyId).Distinct().ToList(), cancellationToken);
        var items = page.Items.Select(i => new OpenItemDto(i.Id, i.PartyId, names.GetValueOrDefault(i.PartyId)?.Code, names.GetValueOrDefault(i.PartyId)?.Name, i.LedgerAccountId,
            i.OrganizationUnitId, i.JournalId, i.JournalNumber, i.Kind, i.Side, i.DocumentRef, i.DocumentDate, i.DueDate, i.OriginalAmount, i.OpenAmount, i.Status, i.RowVersion)).ToList();
        return new PagedResult<OpenItemDto>(items, page.PageNumber, page.PageSize, page.TotalCount);
    }
}

/// <summary>Party ledger: opening balance, posted party lines with running balance, closing balance (default: current year to date).</summary>
public static class GetPartyLedgerHandler
{
    public static async Task<PartyLedgerDto> Handle(
        GetPartyLedger query, FinancialEntityGuard guard, PartyRules rules, IOpenItemRepository openItems, IChartLookup chart, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = await rules.RequireAsync(company.Id, query.Id, cancellationToken);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var to = query.To ?? today;
        var from = query.From ?? new DateOnly(to.Year, 1, 1);
        var opening = await openItems.LedgerOpeningAsync(company.Id, party.Id, query.AccountId, from, cancellationToken);
        var rows = await openItems.LedgerAsync(company.Id, party.Id, query.AccountId, from, to, cancellationToken);
        var codes = await AccountCodesAsync(chart, company.Id, rows.Select(r => r.LedgerAccountId).Distinct().ToList(), cancellationToken);
        var balance = opening;
        var lines = new List<PartyLedgerLineDto>(rows.Count);
        foreach (var r in rows)
        {
            balance += r.Debit - r.Credit;
            lines.Add(new PartyLedgerLineDto(r.PostingDate, r.JournalNumber, r.JournalType, r.JournalId, r.LedgerAccountId, codes.GetValueOrDefault(r.LedgerAccountId), r.DocumentRef, r.Description, r.Debit, r.Credit, balance));
        }

        return new PartyLedgerDto(party.Id, party.Code, party.Name, from, to, opening, lines, balance);
    }

    /// <summary>Account codes for display; best effort (none when Accounting Configuration is unavailable).</summary>
    internal static async Task<IReadOnlyDictionary<Guid, string>> AccountCodesAsync(IChartLookup chart, Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        try
        {
            return (await chart.GetAccountsAsync(organizationId, ids, cancellationToken)).Where(a => a.Value.Found).ToDictionary(a => a.Key, a => a.Value.Code);
        }
        catch (DependencyUnavailableException)
        {
            return new Dictionary<Guid, string>();
        }
    }
}

/// <summary>Sub-ledger check (exit X5): per control account, GL balance of party lines = Σ open items; unassigned lines listed.</summary>
public static class VerifyOpenItemsHandler
{
    public static async Task<IReadOnlyList<OpenItemVerifyDto>> Handle(VerifyOpenItems query, FinancialEntityGuard guard, IOpenItemRepository openItems, IChartLookup chart, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var rows = await openItems.VerifyAsync(company.Id, query.AccountId, cancellationToken);
        IReadOnlyDictionary<Guid, AccountFacts> facts = new Dictionary<Guid, AccountFacts>();
        if (rows.Count > 0)
        {
            try
            {
                facts = await chart.GetAccountsAsync(company.Id, rows.Select(r => r.LedgerAccountId).ToList(), cancellationToken);
            }
            catch (DependencyUnavailableException)
            {
                // Names are optional; the amounts are complete without them.
            }
        }

        return rows.Select(r => new OpenItemVerifyDto(r.LedgerAccountId, facts.GetValueOrDefault(r.LedgerAccountId)?.Code, facts.GetValueOrDefault(r.LedgerAccountId)?.Name,
            r.PartyLinesBalance, r.OpenItemsBalance, r.UnassignedBalance, r.PartyLinesBalance - r.OpenItemsBalance)).ToList();
    }
}
