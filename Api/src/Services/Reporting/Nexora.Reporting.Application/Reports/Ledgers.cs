using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Reports;

/// <summary>General Ledger (FinancialReports.md §1.6): accounts (empty = every account with lines or an opening balance), range by periods or dates (X2).</summary>
public sealed record GetGeneralLedger(
    Guid? PeriodFrom, Guid? PeriodTo, DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? AccountIds, IReadOnlyList<Guid>? UnitIds,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

/// <summary>Account Ledger: one account, optional party filter.</summary>
public sealed record GetAccountLedger(
    Guid AccountId, Guid? PeriodFrom, Guid? PeriodTo, DateOnly? From, DateOnly? To, Guid? PartyId, IReadOnlyList<Guid>? UnitIds,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

/// <summary>An account of the ledger with its opening, range totals and closing (debit-positive, X8).</summary>
public sealed record LedgerReportAccountDto(
    Guid Id, string Code, string Name, string? NormalBalance, bool Active, bool IsUnsynchronised, decimal OpeningBalance, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance);

/// <summary>A ledger line; <c>RunningBalance</c> = the account's opening plus every line up to and including this one (debit-positive).</summary>
public sealed record LedgerReportLineDto(
    Guid AccountId, DateOnly PostingDate, Guid JournalId, string JournalNumber, string JournalType, string JournalClass, int LineNo, string Description,
    Guid? PartyId, string? PartyName, string? DocumentRef, Guid UnitId, string? UnitCode, decimal Debit, decimal Credit, decimal RunningBalance);

public sealed record LedgerReportDto(
    DateOnly From, DateOnly To, Guid? PartyId, IReadOnlyList<LedgerReportAccountDto> Accounts, PagedResult<LedgerReportLineDto> Lines, ReportMeta Meta);

public sealed class GetGeneralLedgerValidator : AbstractValidator<GetGeneralLedger>
{
    public GetGeneralLedgerValidator()
    {
        RuleFor(q => q).Must(q => LedgerRange.ExactlyOnePair(q.PeriodFrom, q.PeriodTo, q.From, q.To))
            .WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give either periodFrom and periodTo, or from and to.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To)
            .WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public sealed class GetAccountLedgerValidator : AbstractValidator<GetAccountLedger>
{
    public GetAccountLedgerValidator()
    {
        RuleFor(q => q.AccountId).NotEmpty().WithErrorCode(ReportErrors.AccountRequired).WithMessage("Choose an account.");
        RuleFor(q => q).Must(q => LedgerRange.ExactlyOnePair(q.PeriodFrom, q.PeriodTo, q.From, q.To))
            .WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give either periodFrom and periodTo, or from and to.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To)
            .WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class LedgerRange
{
    public static bool ExactlyOnePair(Guid? periodFrom, Guid? periodTo, DateOnly? from, DateOnly? to)
    {
        var periods = periodFrom.HasValue && periodTo.HasValue && !from.HasValue && !to.HasValue;
        var dates = from.HasValue && to.HasValue && !periodFrom.HasValue && !periodTo.HasValue;
        return periods ^ dates;
    }

    /// <summary>The date range: the periods' first and last day, or the dates as given.</summary>
    public static async Task<(DateOnly From, DateOnly To)> ResolveAsync(IReportReader reader, Guid companyId, Guid? periodFrom, Guid? periodTo, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (from is { } f && to is { } t)
        {
            return (f, t);
        }

        var range = ReportPeriods.Range(await reader.PeriodsAsync(companyId, cancellationToken), periodFrom!.Value, periodTo!.Value);
        return (range.From.StartDate, range.To.EndDate);
    }
}

/// <summary>Builds both ledgers – the same opening, order and running balance as the Engine ledger (PostingEngine.md §1.5).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LedgerReportBuilder(ReportGate gate, IReportReader reader, IOptions<ReportingOptions> options)
{
    public async Task<LedgerReportDto> BuildAsync(
        ReportContext report, DateOnly from, DateOnly to, IReadOnlyList<Guid>? requestedAccounts, Guid? partyId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var company = report.CompanyId;
        var accounts = (await reader.AccountsAsync(company, cancellationToken)).ToDictionary(a => a.Id);

        // X12: an account the store does not know answers with its rows (placeholder details) when it has rows in the scope; otherwise 404.
        var requested = requestedAccounts?.Distinct().ToList();
        foreach (var id in requested ?? [])
        {
            if (!accounts.ContainsKey(id) && !await reader.AccountHasLinesAsync(company, report.Scope, id, cancellationToken))
            {
                throw new NotFoundException("Ledger account", id);
            }
        }

        var filter = new LedgerFilter(from, to, requested is { Count: > 0 } ? requested : null, partyId);
        var totals = (await reader.LedgerTotalsAsync(company, report.Scope, filter, cancellationToken)).ToDictionary(t => t.AccountId);
        var lineCount = totals.Values.Sum(t => t.Lines);
        if (lineCount > options.Value.InteractiveMaxRows)
        {
            throw new ReportTooLargeException(lineCount, options.Value.InteractiveMaxRows);
        }

        IReadOnlyDictionary<Guid, decimal> opening = partyId is null
            ? (await reader.CumulativeAsync(company, report.Scope, from.AddDays(-1), filter.AccountIds, cancellationToken))
                .GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.Sum(t => t.Debit - t.Credit))
            : await reader.LedgerOpeningFromLinesAsync(company, report.Scope, filter, cancellationToken);

        var ids = (requested is { Count: > 0 } ? requested : totals.Keys.Union(opening.Where(o => o.Value != 0).Select(o => o.Key))).Distinct();
        var accountRows = ids.Select(id =>
            {
                var o = opening.GetValueOrDefault(id);
                var t = totals.GetValueOrDefault(id);
                var (debit, credit) = (t?.Debit ?? 0m, t?.Credit ?? 0m);
                return accounts.TryGetValue(id, out var a)
                    ? new LedgerReportAccountDto(a.Id, a.Code, a.Name, a.NormalBalance, a.Active, false, o, debit, credit, o + debit - credit)
                    : new LedgerReportAccountDto(id, "?", "Account not yet synchronised", null, true, true, o, debit, credit, o + debit - credit);
            })
            .OrderBy(a => a.IsUnsynchronised).ThenBy(a => a.Code, StringComparer.Ordinal).ToList();

        var page = await reader.LedgerLinesAsync(company, report.Scope, filter, PagingLimits.Skip(pageNumber, pageSize), pageSize, cancellationToken);
        var units = await reader.UnitNamesAsync(page.Select(l => l.UnitId).Distinct().ToList(), cancellationToken);
        var parties = await reader.PartyNamesAsync(company, page.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct().ToList(), cancellationToken);
        var lines = page.Select(l => new LedgerReportLineDto(
            l.AccountId, l.PostingDate, l.JournalId, l.JournalNumber, l.JournalType, l.JournalClass, l.LineNo, l.Description, l.PartyId,
            l.PartyId is { } p && parties.TryGetValue(p, out var pn) ? pn.Name : null, l.DocumentRef, l.UnitId, units.TryGetValue(l.UnitId, out var u) ? u.Code : null,
            l.Debit, l.Credit, opening.GetValueOrDefault(l.AccountId) + l.RunningInRange)).ToList();

        var meta = await gate.MetaAsync(report, accountRows.Any(a => a.IsUnsynchronised), cancellationToken);
        return new LedgerReportDto(from, to, partyId, accountRows, new PagedResult<LedgerReportLineDto>(lines, pageNumber, pageSize, lineCount), meta);
    }
}

public static class GetGeneralLedgerHandler
{
    public static async Task<LedgerReportDto> Handle(GetGeneralLedger query, ReportGate gate, IReportReader reader, LedgerReportBuilder builder, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var (from, to) = await LedgerRange.ResolveAsync(reader, report.CompanyId, query.PeriodFrom, query.PeriodTo, query.From, query.To, cancellationToken);
        return await builder.BuildAsync(report, from, to, query.AccountIds, null, query.PageNumber, query.PageSize, cancellationToken);
    }
}

public static class GetAccountLedgerHandler
{
    public static async Task<LedgerReportDto> Handle(GetAccountLedger query, ReportGate gate, IReportReader reader, LedgerReportBuilder builder, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var (from, to) = await LedgerRange.ResolveAsync(reader, report.CompanyId, query.PeriodFrom, query.PeriodTo, query.From, query.To, cancellationToken);
        return await builder.BuildAsync(report, from, to, [query.AccountId], query.PartyId, query.PageNumber, query.PageSize, cancellationToken);
    }
}
