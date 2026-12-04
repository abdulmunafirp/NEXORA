using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Application.Ledger;

/// <summary>General ledger of one account over a date range, optionally one branch (PostingEngine.md §1.5).</summary>
public sealed record GetLedger(Guid AccountId, DateOnly From, DateOnly To, Guid? UnitId, int PageNumber, int PageSize);

/// <summary>Every ledger line of the same criteria (up to <c>Export:MaxRows</c>), audited.</summary>
public sealed record ExportLedger(Guid AccountId, DateOnly From, DateOnly To, Guid? UnitId);

/// <summary>Accounts, branches and the default range of the ledger screen.</summary>
public sealed record GetLedgerForm;

public sealed record LedgerAccountDto(Guid Id, string Code, string Name, string AccountTypeCode, string NormalBalance, bool Active);

/// <summary>A ledger line; <c>RunningBalance</c> = opening balance plus every line up to and including this one (debit positive).</summary>
public sealed record LedgerLineDto(DateOnly PostingDate, Guid JournalId, string JournalNumber, string JournalType, int LineNo, string Description,
    Guid OrganizationUnitId, string? UnitCode, decimal Debit, decimal Credit, decimal RunningBalance);

/// <summary>A ledger page. Balances are debit-positive; the screen shows them on the account's normal side.</summary>
public sealed record LedgerDto(LedgerAccountDto Account, DateOnly From, DateOnly To, Guid? UnitId, decimal OpeningBalance, decimal TotalDebit, decimal TotalCredit,
    decimal ClosingBalance, PagedResult<LedgerLineDto> Lines);

public sealed record LedgerFormDto(IReadOnlyList<LedgerAccountDto> Accounts, IReadOnlyList<JournalBranchDto> Branches, DateOnly DefaultFrom, DateOnly DefaultTo);

public sealed class GetLedgerValidator : AbstractValidator<GetLedger>
{
    public GetLedgerValidator()
    {
        RuleFor(q => q.AccountId).NotEmpty().WithMessage("Choose an account.");
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("to").WithErrorCode("ledger.range_invalid").WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public sealed class ExportLedgerValidator : AbstractValidator<ExportLedger>
{
    public ExportLedgerValidator()
    {
        RuleFor(q => q.AccountId).NotEmpty().WithMessage("Choose an account.");
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("to").WithErrorCode("ledger.range_invalid").WithMessage("The end date must not be before the start date.");
    }
}

/// <summary>The services the ledger reads need.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LedgerWorkspace(FinancialEntityGuard guard, ILedgerReader reader, IChartLookup chart, IUnitDirectory units)
{
    public FinancialEntityGuard Guard => guard;

    public ILedgerReader Reader => reader;

    /// <summary>The account (inactive accounts too) or 404.</summary>
    public async Task<LedgerAccountDto> AccountAsync(Guid organizationId, Guid accountId, CancellationToken cancellationToken)
    {
        var facts = await chart.GetAccountsAsync(organizationId, [accountId], cancellationToken);
        return facts.TryGetValue(accountId, out var a) && a.Found
            ? new LedgerAccountDto(a.Id, a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, a.Active)
            : throw new NotFoundException("Ledger account", accountId);
    }

    /// <summary>Lines of one page with the running balance continued from the opening and the rows before the page.</summary>
    public async Task<(PagedResult<LedgerLineDto> Lines, LedgerLinePage Page)> LinesAsync(LedgerLineQuery query, decimal opening, CancellationToken cancellationToken)
    {
        var page = await reader.LinesAsync(query, cancellationToken);
        var codes = await units.NamesAsync(page.Rows.Select(r => r.OrganizationUnitId).Distinct().ToList(), cancellationToken);
        var running = opening + page.BeforePage;
        var lines = page.Rows.Select(r =>
        {
            running += r.BaseDebit - r.BaseCredit;
            return new LedgerLineDto(r.PostingDate, r.JournalId, r.JournalNumber, r.JournalType, r.LineNo, r.Description, r.OrganizationUnitId,
                codes.TryGetValue(r.OrganizationUnitId, out var u) ? u.Code : null, r.BaseDebit, r.BaseCredit, running);
        }).ToList();
        return (new PagedResult<LedgerLineDto>(lines, query.PageNumber, query.PageSize, page.Total), page);
    }

    public async Task<decimal> OpeningAsync(Guid organizationId, Guid accountId, Guid? unitId, DateOnly from, CancellationToken cancellationToken) =>
        (await reader.TotalsThroughAsync(organizationId, accountId, unitId, from.AddDays(-1), cancellationToken)).Sum(t => t.Net);
}

public static class GetLedgerHandler
{
    public static async Task<LedgerDto> Handle(GetLedger query, LedgerWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        var account = await ws.AccountAsync(company.Id, query.AccountId, cancellationToken);
        var opening = await ws.OpeningAsync(company.Id, query.AccountId, query.UnitId, query.From, cancellationToken);
        var (lines, page) = await ws.LinesAsync(new LedgerLineQuery(company.Id, query.AccountId, query.UnitId, query.From, query.To, query.PageNumber, query.PageSize), opening, cancellationToken);
        return new LedgerDto(account, query.From, query.To, query.UnitId, opening, page.RangeDebit, page.RangeCredit, opening + page.RangeDebit - page.RangeCredit, lines);
    }
}

public static class ExportLedgerHandler
{
    public static async Task<ExportResult<LedgerLineDto>> Handle(
        ExportLedger query, LedgerWorkspace ws, IOptions<ExportOptions> options, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        var account = await ws.AccountAsync(company.Id, query.AccountId, cancellationToken);
        var maxRows = options.Value.MaxRows;
        var opening = await ws.OpeningAsync(company.Id, query.AccountId, query.UnitId, query.From, cancellationToken);
        var (lines, _) = await ws.LinesAsync(new LedgerLineQuery(company.Id, query.AccountId, query.UnitId, query.From, query.To, 1, maxRows), opening, cancellationToken);
        var result = ExportResult<LedgerLineDto>.FromPage(lines, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "accounts.ledger.exported", "LedgerAccount", result, new Dictionary<string, object?>
        {
            ["accountId"] = account.Id, ["accountCode"] = account.Code, ["from"] = query.From.ToString("yyyy-MM-dd"), ["to"] = query.To.ToString("yyyy-MM-dd"), ["unitId"] = query.UnitId,
        }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetLedgerFormHandler
{
    public static async Task<LedgerFormDto> Handle(
        GetLedgerForm query, FinancialEntityGuard guard, IChartReader chart, IPeriodLookup periods, IDataScope dataScope, IAccountingOrganizationRepository organizations,
        IOrganizationDirectory directory, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var snapshot = await chart.GetChartAsync(company.Id, cancellationToken);
        var accounts = snapshot.Accounts.OrderBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .Select(a => new LedgerAccountDto(a.Id, a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, a.Active)).ToList();
        var branches = await GetJournalFormBranchesHandler.Handle(new GetJournalFormBranches(), guard, dataScope, organizations, directory, timeProvider, cancellationToken);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var period = await periods.GetPeriodForDateAsync(company.Id, today, cancellationToken);
        var from = period?.StartDate ?? new DateOnly(today.Year, today.Month, 1);
        var to = period?.EndDate ?? from.AddMonths(1).AddDays(-1);
        return new LedgerFormDto(accounts, branches, from, to);
    }
}
