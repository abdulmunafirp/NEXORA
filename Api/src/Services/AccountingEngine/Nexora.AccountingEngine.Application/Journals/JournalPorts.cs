using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Journal limits (section <c>Journals</c>): technical, not business settings (Phase2A_Overview.md §4.6).</summary>
public sealed class JournalOptions
{
    public const string SectionName = "Journals";

    public int MaxLines { get; set; } = 500;
}

/// <summary>A page request of the journal list (data-scope filters apply on top).</summary>
public sealed record JournalSearch(
    Guid OrganizationId,
    string? Search,
    IReadOnlyList<string>? Statuses,
    Guid? PeriodId,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    Guid? OrganizationUnitId,
    string? JournalType,
    string? SortBy,
    bool Descending,
    int PageNumber,
    int PageSize,
    Guid? BankAccountId = null,
    Guid? PartyId = null);

/// <summary>Persistence of journals. Reads go through the data-scope query filters (company, branches, own records).</summary>
public interface IJournalRepository
{
    /// <summary>A journal of the company with its lines, or null when it does not exist or is outside the caller's scope.</summary>
    Task<Journal?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>A journal by id with its lines (message handlers: call inside <c>IDataScope.IgnoreDataScope</c>).</summary>
    Task<Journal?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The company's opening journal that is not cancelled, rejected or reversed (with lines, tracked), regardless of data scope.</summary>
    Task<Journal?> FindOpeningAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Submitted / under approval / approved journals of the company dated in the period, by status (all branches).</summary>
    Task<IReadOnlyDictionary<string, int>> CountPendingByStatusAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken);

    /// <summary>Submitted / under approval / approved journals of the company with a line on the account (all branches).</summary>
    Task<int> CountPendingWithAccountAsync(Guid organizationId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>Whether the account has GL rows and its balance (Σ base debit − base credit) over the whole company, regardless of data scope.</summary>
    Task<(bool HasPostings, decimal Balance)> AccountPostingsAsync(Guid organizationId, Guid accountId, CancellationToken cancellationToken);

    Task<PagedResult<Journal>> SearchAsync(JournalSearch search, CancellationToken cancellationToken);

    Task<IReadOnlyList<JournalStatusChange>> ListHistoryAsync(Guid journalId, CancellationToken cancellationToken);

    /// <summary>The next working reference <c>DR-000123</c> (database sequence; gaps allowed – not the accounting number).</summary>
    Task<string> NextDraftNumberAsync(CancellationToken cancellationToken);

    void Add(Journal journal);

    void Add(JournalStatusChange change);

    void ExpectVersion(Journal journal, uint rowVersion);

    /// <summary>Reads the journal's row again (after a row lock: another transaction may have changed it).</summary>
    Task ReloadAsync(Journal journal, CancellationToken cancellationToken);
}

/// <summary>Facts of an account from Accounting Configuration (<c>AccountLookup.GetAccounts</c>).</summary>
public sealed record AccountFacts(Guid Id, bool Found, string Code, string Name, bool Active, bool IsPostingAllowed, string AccountTypeCode, string NormalBalance, string? ControlKind, string CurrencyCode, bool IsOpeningDifference = false, bool IsRetainedEarnings = false);

/// <summary>The flagged accounts of a company (null when no account carries the flag).</summary>
public sealed record FlaggedAccounts(Guid? OpeningDifferenceAccountId, Guid? RetainedEarningsAccountId);

/// <summary>Accounts of the company through gRPC (D4: no local chart replica).</summary>
public interface IChartLookup
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<IReadOnlyDictionary<Guid, AccountFacts>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    /// <summary>Every active account of the company that allows postings (journal form), through <c>AccountLookup.GetChart</c>.</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<IReadOnlyList<PostableAccountDto>> GetPostableAccountsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The Opening balance difference and Retained earnings accounts (<c>AccountLookup.GetFlaggedAccounts</c>).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<FlaggedAccounts> GetFlaggedAccountsAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>An account the journal form offers.</summary>
public sealed record PostableAccountDto(Guid Id, string Code, string Name, string AccountTypeCode, string NormalBalance, string? ControlKind);

/// <summary>A financial period from Accounting Configuration (<c>PeriodService</c>).</summary>
public sealed record PeriodFacts(Guid PeriodId, Guid YearId, string YearCode, int Number, string Name, string Status, DateOnly StartDate = default, DateOnly EndDate = default);

/// <summary>Periods through gRPC; the Engine never stores period status as truth (D3).</summary>
public interface IPeriodLookup
{
    /// <returns>Null when no financial year covers the date.</returns>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<PeriodFacts?> GetPeriodForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken);
}

/// <summary>Codes and names of organisation units (from the projection) for display.</summary>
public interface IUnitDirectory
{
    Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> NamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken);
}

public sealed record JournalLineDto(
    int LineNo,
    Guid LedgerAccountId,
    string? AccountCode,
    string? AccountName,
    Guid OrganizationUnitId,
    string? UnitCode,
    decimal Debit,
    decimal Credit,
    string? Description,
    Guid? PartyId = null,
    string? PartyCode = null,
    string? PartyName = null,
    string? DocumentRef = null,
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    bool IsGenerated = false);

/// <summary>A status change; <c>ChangedByName</c> is the display name of <c>ChangedBy</c> (user id or <c>system</c>).</summary>
public sealed record JournalStatusChangeDto(string? FromStatus, string ToStatus, string? Comment, DateTimeOffset ChangedAt, string ChangedBy, string? ChangedByName);

public sealed record JournalDto(
    Guid Id,
    string DraftNumber,
    string? Number,
    string JournalType,
    string Status,
    DateOnly JournalDate,
    Guid? PeriodId,
    Guid OrganizationUnitId,
    string? UnitCode,
    string? UnitName,
    string Narration,
    string CurrencyCode,
    decimal TotalDebit,
    decimal TotalCredit,
    bool HasControlAccountWarning,
    Guid? CopiedFromJournalId,
    string? CancelReason,
    string? RejectionComment,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    uint RowVersion,
    IReadOnlyList<JournalLineDto> Lines,
    IReadOnlyList<JournalStatusChangeDto> History,
    bool AccountNamesAvailable,
    Guid? SubmittedByUserId,
    Guid? ApprovalInstanceId,
    Guid? ReversalOfJournalId,
    Guid? ReversedByJournalId,
    string? PostedBy,
    DateTimeOffset? PostedAt,
    string? CreatedByName,
    string? SubmittedByName,
    string? PostedByName);

public sealed record JournalListItemDto(
    Guid Id,
    string DraftNumber,
    string? Number,
    string JournalType,
    string Status,
    DateOnly JournalDate,
    Guid? PeriodId,
    Guid OrganizationUnitId,
    string? UnitCode,
    string Narration,
    decimal TotalDebit,
    string CurrencyCode,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    uint RowVersion,
    string? CreatedByName,
    int AttachmentCount = 0);

/// <summary>Answer of a submit: the journal and warnings that did not block it (control accounts, P2A-Q9).</summary>
public sealed record SubmitJournalResultDto(JournalDto Journal, IReadOnlyList<JournalWarningDto> Warnings);

public sealed record JournalWarningDto(string Code, string Message, IReadOnlyList<int> LineNumbers);
