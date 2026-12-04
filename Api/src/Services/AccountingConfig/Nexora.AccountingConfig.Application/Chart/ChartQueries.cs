using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingConfig.Application.Chart;

public sealed record ListAccountTypes;

public sealed record ListStatementClassifications;

/// <summary>The chart of the active organisation as a tree (types → groups → accounts).</summary>
public sealed record GetChartTree(bool IncludeInactive);

public sealed record ListAccountGroups(bool IncludeInactive);

public sealed record GetAccountGroup(Guid Id);

public sealed record GetLedgerAccount(Guid Id);

/// <summary>Sortable fields of the ledger account list.</summary>
public static class LedgerAccountSortFields
{
    public const string Code = "code";
    public const string Name = "name";
    public const string AccountType = "accountTypeCode";
    public const string Active = "active";

    public static IReadOnlyList<string> All { get; } = [Code, Name, AccountType, Active];
}

/// <summary>Filters and order shared by the ledger account list and its export.</summary>
public sealed record LedgerAccountCriteria(
    string? Search = null,
    string? AccountTypeCode = null,
    Guid? GroupId = null,
    string? StatementClassificationCode = null,
    string? ControlKind = null,
    bool? Active = null,
    bool? IsPostingAllowed = null,
    string? SortBy = null,
    string? SortDirection = null)
{
    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["search"] = Search,
        ["accountTypeCode"] = AccountTypeCode,
        ["groupId"] = GroupId,
        ["statementClassificationCode"] = StatementClassificationCode,
        ["controlKind"] = ControlKind,
        ["active"] = Active,
        ["isPostingAllowed"] = IsPostingAllowed,
        ["sortBy"] = SortBy,
        ["sortDirection"] = SortDirection,
    };
}

public sealed record SearchLedgerAccounts(LedgerAccountCriteria Criteria, int PageNumber, int PageSize);

public sealed record ExportLedgerAccounts(LedgerAccountCriteria Criteria);

public sealed class LedgerAccountCriteriaValidator : AbstractValidator<LedgerAccountCriteria>
{
    public LedgerAccountCriteriaValidator()
    {
        RuleFor(c => c.Search).ValidSearchText();
        RuleFor(c => c.SortBy).ValidSortBy(LedgerAccountSortFields.All);
        RuleFor(c => c.SortDirection).ValidSortDirection();
    }
}

public sealed class SearchLedgerAccountsValidator : AbstractValidator<SearchLedgerAccounts>
{
    public SearchLedgerAccountsValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new LedgerAccountCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportLedgerAccountsValidator : AbstractValidator<ExportLedgerAccounts>
{
    public ExportLedgerAccountsValidator() => RuleFor(q => q.Criteria).NotNull().SetValidator(new LedgerAccountCriteriaValidator());
}

public static class ListAccountTypesHandler
{
    public static async Task<IReadOnlyList<AccountTypeDto>> Handle(ListAccountTypes query, IChartRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListAccountTypesAsync(cancellationToken)).OrderBy(t => t.SortOrder)
            .Select(t => new AccountTypeDto(t.Code, t.Name, t.NormalBalance, t.Statement, t.SortOrder)).ToList();
}

public static class ListStatementClassificationsHandler
{
    public static async Task<IReadOnlyList<StatementClassificationDto>> Handle(ListStatementClassifications query, IChartRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListClassificationsAsync(cancellationToken)).OrderBy(c => c.SortOrder)
            .Select(c => new StatementClassificationDto(c.Code, c.Name, c.AccountTypeCode, c.SortOrder)).ToList();
}

public static class ListAccountGroupsHandler
{
    public static async Task<IReadOnlyList<AccountGroupDto>> Handle(ListAccountGroups query, FinancialEntityGuard guard, IChartRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await repository.ListGroupsAsync(company.Id, cancellationToken))
            .Where(g => query.IncludeInactive || g.Active)
            .OrderBy(g => g.Path, StringComparer.Ordinal)
            .Select(AccountGroupEvents.ToDto)
            .ToList();
    }
}

public static class GetAccountGroupHandler
{
    public static async Task<AccountGroupDto> Handle(GetAccountGroup query, FinancialEntityGuard guard, ChartRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return AccountGroupEvents.ToDto(await rules.GroupAsync(company.Id, query.Id, cancellationToken));
    }
}

public static class GetLedgerAccountHandler
{
    public static async Task<LedgerAccountDto> Handle(GetLedgerAccount query, FinancialEntityGuard guard, ChartRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var account = await rules.AccountAsync(company.Id, query.Id, cancellationToken);
        return LedgerAccountEvents.ToDto(account, await rules.GroupAsync(company.Id, account.GroupId, cancellationToken));
    }
}

public static class SearchLedgerAccountsHandler
{
    public static async Task<PagedResult<LedgerAccountDto>> Handle(SearchLedgerAccounts query, FinancialEntityGuard guard, IChartRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await LedgerAccountListing.SearchAsync(repository, company.Id, query.Criteria, query.PageNumber, query.PageSize, cancellationToken);
    }
}

/// <summary>Export of the ledger account list (same filters and order), up to <c>Export:MaxRows</c>; audited (<c>accounts.coa.exported</c>).</summary>
public static class ExportLedgerAccountsHandler
{
    public static async Task<ExportResult<LedgerAccountDto>> Handle(
        ExportLedgerAccounts query, FinancialEntityGuard guard, IChartRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var maxRows = options.Value.MaxRows;
        var page = await LedgerAccountListing.SearchAsync(repository, company.Id, query.Criteria, 1, maxRows, cancellationToken);
        var result = ExportResult<LedgerAccountDto>.FromPage(page, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.MasterData, "accounts.coa.exported", "LedgerAccount", result, query.Criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

/// <summary>Search of the ledger account list shared by the list and the export.</summary>
public static class LedgerAccountListing
{
    public static async Task<PagedResult<LedgerAccountDto>> SearchAsync(IChartRepository repository, Guid organizationId, LedgerAccountCriteria criteria, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var groups = (await repository.ListGroupsAsync(organizationId, cancellationToken)).ToDictionary(g => g.Id);
        var groupPath = criteria.GroupId is { } groupId ? (groups.TryGetValue(groupId, out var group) ? group.Path : "/none/") : null;
        var search = new LedgerAccountSearch(organizationId, criteria.Search?.Trim(), criteria.AccountTypeCode, groupPath, criteria.StatementClassificationCode,
            criteria.ControlKind, criteria.Active, criteria.IsPostingAllowed, criteria.SortBy, SortDirections.IsDescending(criteria.SortDirection, false), pageNumber, pageSize);
        var page = await repository.SearchAccountsAsync(search, cancellationToken);
        var items = page.Items.Select(a => LedgerAccountEvents.ToDto(a, groups[a.GroupId])).ToList();
        return new PagedResult<LedgerAccountDto>(items, page.PageNumber, page.PageSize, page.TotalCount);
    }
}
