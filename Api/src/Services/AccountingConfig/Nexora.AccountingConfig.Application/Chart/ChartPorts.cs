using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>A page request of the ledger account list (all filters optional).</summary>
public sealed record LedgerAccountSearch(
    Guid OrganizationId,
    string? Search,
    string? AccountTypeCode,
    string? GroupPath,
    string? StatementClassificationCode,
    string? ControlKind,
    bool? Active,
    bool? IsPostingAllowed,
    string? SortBy,
    bool Descending,
    int PageNumber,
    int PageSize);

/// <summary>Persistence of the Chart of Accounts. Every read is limited to one company.</summary>
public interface IChartRepository
{
    Task<IReadOnlyList<AccountType>> ListAccountTypesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<StatementClassification>> ListClassificationsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountGroup>> ListGroupsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<AccountGroup?> GetGroupAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<LedgerAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Whether a year of the company is closing or closed: its Retained Earnings flag is then locked (YearEndClosing.md §1.1).</summary>
    Task<bool> YearCloseUsedAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<LedgerAccount?> GetAccountAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<LedgerAccount>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<PagedResult<LedgerAccount>> SearchAccountsAsync(LedgerAccountSearch search, CancellationToken cancellationToken);

    /// <summary>Whether a group or an account of the company already uses the code (ignoring case), apart from <paramref name="exceptId"/>.</summary>
    Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken);

    /// <summary>Whether the company has any group or account.</summary>
    Task<bool> HasAnyNodeAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Whether the group has an active child group or an active account.</summary>
    Task<bool> HasActiveChildrenAsync(Guid groupId, CancellationToken cancellationToken);

    /// <summary>Ids of every account in the subtree below a group path (including the group itself).</summary>
    Task<IReadOnlyList<Guid>> ListAccountIdsInSubtreeAsync(Guid organizationId, string groupPath, CancellationToken cancellationToken);

    /// <summary>
    /// Serialises chart writes of one company (code uniqueness across groups and accounts): held until disposed, after
    /// the unit of work has committed.
    /// </summary>
    Task<IAsyncDisposable> LockChartAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(AccountGroup group);

    void Add(LedgerAccount account);

    /// <summary>Sets the row version the client last saw; saving fails with 409 when the row changed since.</summary>
    void ExpectVersion(object entity, uint rowVersion);

    Task<IReadOnlyList<ChartTemplate>> ListTemplatesAsync(CancellationToken cancellationToken);

    /// <summary>The active template with the code (ignoring case), with its lines.</summary>
    Task<ChartTemplate?> GetActiveTemplateAsync(string code, CancellationToken cancellationToken);

    /// <summary>Every version of a template code (ignoring case).</summary>
    Task<IReadOnlyList<ChartTemplate>> ListTemplateVersionsAsync(string code, CancellationToken cancellationToken);

    void Add(ChartTemplate template);

    /// <summary>The company's accounting standard, or null when none is recorded.</summary>
    Task<CompanyChartProfile?> GetProfileAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(CompanyChartProfile profile);
}

/// <summary>Posting activity of an account in the Accounting Engine (ChartOfAccounts.md §1.4 step 4).</summary>
/// <param name="HasPostings">At least one GL entry exists.</param>
/// <param name="BalanceIsZero">The balance over all periods is zero.</param>
/// <param name="PendingJournalCount">Submitted, under-approval or approved journals using the account.</param>
public sealed record AccountActivity(bool HasPostings, bool BalanceIsZero, int PendingJournalCount)
{
    public static AccountActivity None { get; } = new(false, true, 0);
}

/// <summary>
/// Asks the Accounting Engine about postings (<c>PostingStatus.GetAccountActivity</c>). Postings exist from C8;
/// until then the Engine answers "no postings" and reports pending journals.
/// </summary>
public interface IAccountActivityChecker
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine could not answer.</exception>
    Task<IReadOnlyDictionary<Guid, AccountActivity>> GetAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);
}

public sealed record AccountTypeDto(string Code, string Name, string NormalBalance, string Statement, int SortOrder);

public sealed record StatementClassificationDto(string Code, string Name, string AccountTypeCode, int SortOrder);

public sealed record AccountGroupDto(
    Guid Id,
    Guid? ParentId,
    string AccountTypeCode,
    string Code,
    string Name,
    int SortOrder,
    string Path,
    int Depth,
    bool Active,
    uint RowVersion);

public sealed record LedgerAccountDto(
    Guid Id,
    Guid GroupId,
    string GroupCode,
    string GroupName,
    string AccountTypeCode,
    string Code,
    string Name,
    string? Description,
    string NormalBalance,
    bool IsContra,
    string StatementClassificationCode,
    string CashFlowCategory,
    bool IsPostingAllowed,
    string? ControlKind,
    string CurrencyCode,
    int SortOrder,
    bool Active,
    uint RowVersion,
    bool IsOpeningDifference = false,
    bool IsRetainedEarnings = false);

/// <summary>Kinds of tree nodes.</summary>
public static class ChartNodeKinds
{
    public const string Type = "Type";
    public const string Group = "Group";
    public const string Account = "Account";
}

/// <summary>A node of the chart tree: the five types on top, then groups, accounts as leaves.</summary>
public sealed record ChartTreeNodeDto(
    string Kind,
    string Key,
    Guid? Id,
    string Code,
    string Name,
    string AccountTypeCode,
    bool Active,
    bool? IsPostingAllowed,
    string? ControlKind,
    string? NormalBalance,
    bool? IsContra,
    IReadOnlyList<ChartTreeNodeDto> Children);

public sealed record ChartTreeDto(Guid OrganizationId, bool IsEmpty, int GroupCount, int AccountCount, IReadOnlyList<ChartTreeNodeDto> Nodes);

public sealed record ChartTemplateDto(string Code, int Version, string Name, string? Description, int GroupCount, int AccountCount, string AccountingStandard);

public sealed record ApplyChartTemplateResultDto(string TemplateCode, int Version, int GroupCount, int AccountCount, string AccountingStandard);
