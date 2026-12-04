using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Sortable fields of the journal list.</summary>
public static class JournalSortFields
{
    public const string JournalDate = "journalDate";
    public const string DraftNumber = "draftNumber";
    public const string Number = "number";
    public const string Status = "status";
    public const string TotalDebit = "totalDebit";

    public static IReadOnlyList<string> All { get; } = [JournalDate, DraftNumber, Number, Status, TotalDebit];
}

/// <summary>Filters and order shared by the journal list and its export. <c>Status</c> also accepts <c>pending</c>.</summary>
public sealed record JournalCriteria(
    string? Search = null,
    string? Status = null,
    Guid? PeriodId = null,
    DateOnly? DateFrom = null,
    DateOnly? DateTo = null,
    Guid? OrganizationUnitId = null,
    string? JournalType = null,
    string? SortBy = null,
    string? SortDirection = null,
    Guid? BankAccountId = null,
    Guid? PartyId = null)
{
    public const string PendingStatus = "pending";

    public JournalSearch ToSearch(Guid organizationId, int pageNumber, int pageSize) => new(
        organizationId, Search?.Trim(), Statuses(), PeriodId, DateFrom, DateTo, OrganizationUnitId, JournalType,
        SortBy, SortDirections.IsDescending(SortDirection, SortBy is null), pageNumber, pageSize, BankAccountId, PartyId);

    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["search"] = Search, ["status"] = Status, ["periodId"] = PeriodId, ["dateFrom"] = DateFrom?.ToString("yyyy-MM-dd"),
        ["dateTo"] = DateTo?.ToString("yyyy-MM-dd"), ["organizationUnitId"] = OrganizationUnitId, ["journalType"] = JournalType,
        ["sortBy"] = SortBy, ["sortDirection"] = SortDirection, ["bankAccountId"] = BankAccountId, ["partyId"] = PartyId,
    };

    private IReadOnlyList<string>? Statuses() => Status switch
    {
        null or "" => null,
        PendingStatus => JournalStatuses.Pending,
        _ => [Status],
    };
}

public sealed record SearchJournals(JournalCriteria Criteria, int PageNumber, int PageSize);

public sealed record ExportJournals(JournalCriteria Criteria);

public sealed record GetJournal(Guid Id);

public sealed class JournalCriteriaValidator : AbstractValidator<JournalCriteria>
{
    private static readonly string[] Statuses =
        [JournalCriteria.PendingStatus, JournalStatuses.Draft, JournalStatuses.Submitted, JournalStatuses.UnderApproval, JournalStatuses.Approved,
         JournalStatuses.Rejected, JournalStatuses.Cancelled, JournalStatuses.Posted, JournalStatuses.Reversed];

    public JournalCriteriaValidator()
    {
        RuleFor(c => c.Search).ValidSearchText();
        RuleFor(c => c.Status).Must(s => s is null || Statuses.Contains(s)).WithErrorCode("journal.status_invalid").WithMessage($"Status must be one of: {string.Join(", ", Statuses)}.");
        RuleFor(c => c.SortBy).ValidSortBy(JournalSortFields.All);
        RuleFor(c => c.SortDirection).ValidSortDirection();
    }
}

public sealed class SearchJournalsValidator : AbstractValidator<SearchJournals>
{
    public SearchJournalsValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new JournalCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportJournalsValidator : AbstractValidator<ExportJournals>
{
    public ExportJournalsValidator() => RuleFor(q => q.Criteria).NotNull().SetValidator(new JournalCriteriaValidator());
}

public static class SearchJournalsHandler
{
    public static async Task<PagedResult<JournalListItemDto>> Handle(SearchJournals query, FinancialEntityGuard guard, IJournalRepository repository, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await repository.SearchAsync(query.Criteria.ToSearch(company.Id, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<JournalListItemDto>(await reader.ListItemsAsync(page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

/// <summary>Export of the journal list (same filters and order), up to <c>Export:MaxRows</c>; audited (<c>accounts.journal.exported</c>).</summary>
public static class ExportJournalsHandler
{
    public static async Task<ExportResult<JournalListItemDto>> Handle(
        ExportJournals query, FinancialEntityGuard guard, IJournalRepository repository, JournalReader reader, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var maxRows = options.Value.MaxRows;
        var page = await repository.SearchAsync(query.Criteria.ToSearch(company.Id, 1, maxRows), cancellationToken);
        var rows = new PagedResult<JournalListItemDto>(await reader.ListItemsAsync(page.Items, cancellationToken), 1, maxRows, page.TotalCount);
        var result = ExportResult<JournalListItemDto>.FromPage(rows, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "accounts.journal.exported", "Journal", result, query.Criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetJournalHandler
{
    public static async Task<JournalDto> Handle(GetJournal query, FinancialEntityGuard guard, IJournalRepository repository, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await reader.ReadAsync(await repository.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Journal", query.Id), cancellationToken);
    }
}

/// <summary>
/// Journal DTOs with branch codes (projection) and account codes / names (Accounting Configuration, best effort: when it
/// is unavailable the journal is still shown, without names, and <c>AccountNamesAvailable</c> is false).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class JournalReader(IJournalRepository repository, IChartLookup chart, IUnitDirectory units, IUserNameResolver users, IPartyRepository parties, ILogger<JournalReader> logger, IAttachmentCountStore attachments)
{
    public async Task<JournalDto> ReadAsync(Journal journal, CancellationToken cancellationToken)
    {
        var names = await units.NamesAsync(journal.Lines.Select(l => l.OrganizationUnitId).Append(journal.OrganizationUnitId).Distinct().ToList(), cancellationToken);
        var accounts = await AccountsAsync(journal, cancellationToken);
        var changes = (await repository.ListHistoryAsync(journal.Id, cancellationToken)).OrderBy(h => h.ChangedAt).ToList();
        var people = await users.ResolveAsync(journal.OrganizationId,
            changes.Select(h => h.ChangedBy).Append(journal.CreatedBy).Append(journal.PostedBy).Append(journal.SubmittedByUserId?.ToString()), cancellationToken);
        var history = changes.Select(h => new JournalStatusChangeDto(h.FromStatus, h.ToStatus, h.Comment, h.ChangedAt, h.ChangedBy, people.NameOf(h.ChangedBy))).ToList();
        var partyIds = journal.Lines.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct().ToList();
        IReadOnlyDictionary<Guid, Domain.Parties.Party> lineParties = partyIds.Count == 0
            ? new Dictionary<Guid, Domain.Parties.Party>()
            : await parties.GetManyAsync(journal.OrganizationId, partyIds, cancellationToken);
        var lines = journal.Lines.OrderBy(l => l.LineNo).Select(l => new JournalLineDto(l.LineNo, l.LedgerAccountId,
            accounts?.GetValueOrDefault(l.LedgerAccountId)?.Code, accounts?.GetValueOrDefault(l.LedgerAccountId)?.Name, l.OrganizationUnitId,
            names.TryGetValue(l.OrganizationUnitId, out var u) ? u.Code : null, l.Debit, l.Credit, l.Description,
            l.PartyId, l.PartyId is { } p ? lineParties.GetValueOrDefault(p)?.Code : null, l.PartyId is { } q ? lineParties.GetValueOrDefault(q)?.Name : null,
            l.DocumentRef, l.DocumentDate, l.DueDate, l.IsGenerated)).ToList();
        var header = names.TryGetValue(journal.OrganizationUnitId, out var h) ? h : default;
        return new JournalDto(journal.Id, journal.DraftNumber, journal.Number, journal.JournalType, journal.Status, journal.JournalDate, journal.PeriodId,
            journal.OrganizationUnitId, header.Code, header.Name, journal.Narration, journal.CurrencyCode, journal.TotalDebit, journal.TotalCredit,
            journal.HasControlAccountWarning, journal.CopiedFromJournalId, journal.CancelReason, journal.RejectionComment, journal.CreatedBy, journal.CreatedAt,
            journal.RowVersion, lines, history, accounts is not null, journal.SubmittedByUserId, journal.ApprovalInstanceId,
            journal.ReversalOfJournalId, journal.ReversedByJournalId, journal.PostedBy, journal.PostedAt,
            people.NameOf(journal.CreatedBy), people.NameOf(journal.SubmittedByUserId), people.NameOf(journal.PostedBy));
    }

    public async Task<IReadOnlyList<JournalListItemDto>> ListItemsAsync(IReadOnlyList<Journal> journals, CancellationToken cancellationToken)
    {
        if (journals.Count == 0)
        {
            return [];
        }

        var names = await units.NamesAsync(journals.Select(j => j.OrganizationUnitId).Distinct().ToList(), cancellationToken);
        var people = await users.ResolveAsync(journals[0].OrganizationId, journals.Select(j => j.CreatedBy), cancellationToken);
        var counts = await attachments.GetAsync(journals.Select(j => j.Id).ToList(), cancellationToken);
        return journals.Select(j => new JournalListItemDto(j.Id, j.DraftNumber, j.Number, j.JournalType, j.Status, j.JournalDate, j.PeriodId, j.OrganizationUnitId,
            names.TryGetValue(j.OrganizationUnitId, out var u) ? u.Code : null, j.Narration, j.TotalDebit, j.CurrencyCode, j.CreatedBy, j.CreatedAt, j.RowVersion,
            people.NameOf(j.CreatedBy), counts.GetValueOrDefault(j.Id))).ToList();
    }

    private async Task<IReadOnlyDictionary<Guid, AccountFacts>?> AccountsAsync(Journal journal, CancellationToken cancellationToken)
    {
        if (journal.Lines.Count == 0)
        {
            return new Dictionary<Guid, AccountFacts>();
        }

        try
        {
            return await chart.GetAccountsAsync(journal.OrganizationId, journal.Lines.Select(l => l.LedgerAccountId).Distinct().ToList(), cancellationToken);
        }
        catch (DependencyUnavailableException ex)
        {
            LogNamesUnavailable(logger, journal.Id, ex.Message);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Account names of journal {JournalId} are not shown: {Reason}")]
    private static partial void LogNamesUnavailable(ILogger logger, Guid journalId, string reason);
}
