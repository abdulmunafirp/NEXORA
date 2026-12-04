using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Reports;

// ---- Ports ------------------------------------------------------------------------------------------------------------

/// <summary>Filters of the journal and voucher registers (RegistersAndSubledgerReports.md §1.1, §1.2).</summary>
public sealed record RegisterFilter(
    DateOnly From, DateOnly To, bool VouchersOnly, IReadOnlyCollection<string>? Types, IReadOnlyCollection<string>? SourceModules, string? NumberFrom, string? NumberTo,
    IReadOnlyCollection<Guid>? BankAccountIds, string? VoucherMode, Guid? PartyId);

/// <summary>One posted journal of a register (header details from its ledger rows; totals in the base currency).</summary>
public sealed record RegisterRow(
    Guid JournalId, string Number, string Type, string JournalClass, DateOnly Date, string? Narration, Guid HeaderUnitId, string SourceModule, string? SourceDocumentType,
    string? SourceDocumentId, DateTimeOffset PostedAt, Guid? PostedByUserId, Guid? ReversalOfJournalId, string? ReversalOfNumber, Guid? ReversedByJournalId,
    string? ReversedByNumber, DateOnly? ReversedOn, decimal Debit, decimal Credit, string? VoucherMode, Guid? BankAccountId, Guid? CounterBankAccountId, string? InstrumentNo,
    DateOnly? InstrumentDate, string? Payee, Guid? PartyId);

public sealed record RegisterPage(IReadOnlyList<RegisterRow> Rows, long Total, decimal TotalDebit, decimal TotalCredit);

/// <summary>Voucher totals per bank / cash account and voucher type.</summary>
public sealed record VoucherTotalRow(Guid? BankAccountId, string Type, long Count, decimal Amount);

/// <summary>A transaction-summary group (keys as text: ids or names).</summary>
public sealed record SummaryRow(string? Key1, string? Key2, long Lines, decimal Debit, decimal Credit);

/// <summary>An open item of a control account with its open amount at the ageing date (§2.2 of the C5 plan) and now.</summary>
public sealed record AgeingItemRow(
    Guid Id, Guid PartyId, Guid UnitId, Guid LedgerAccountId, string JournalNumber, string Kind, string Side, string? DocumentRef, DateOnly DocumentDate, DateOnly DueDate,
    decimal Original, decimal OpenAtDate, decimal OpenNow, string Status);

/// <summary>A party row of a statement: one ledger line on the ledger's control accounts.</summary>
public sealed record StatementLineRow(
    Guid GlEntryId, DateOnly PostingDate, Guid JournalId, string JournalNumber, string JournalType, int LineNo, string? DocumentRef, string Description, Guid UnitId,
    decimal Debit, decimal Credit);

/// <summary>An allocation of a party with its two open items.</summary>
public sealed record StatementAllocationRow(
    Guid Id, DateOnly AllocatedOn, DateOnly? ReversedOn, decimal Amount, string Source, string DebitJournalNumber, string? DebitDocumentRef, string CreditJournalNumber,
    string? CreditDocumentRef);

/// <summary>
/// SQL of the register and sub-ledger reports (C5). Ledger statements carry the report scope like the C3 reads: register rows
/// by the journal's header unit (Z9), lines, open items and allocations by their own unit. All reads in the report session.
/// </summary>
public interface ISubledgerReader
{
    Task<RegisterPage> RegisterAsync(Guid companyId, ReportScope scope, RegisterFilter filter, int offset, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<VoucherTotalRow>> VoucherTotalsAsync(Guid companyId, ReportScope scope, RegisterFilter filter, CancellationToken cancellationToken);

    Task<IReadOnlyList<SummaryRow>> SummaryAsync(
        Guid companyId, ReportScope scope, DateOnly from, DateOnly to, string groupBy, string? thenBy, IReadOnlyCollection<Guid>? accountIds, CancellationToken cancellationToken);

    /// <summary>Open items of the control accounts of <paramref name="controlKind"/> open at <paramref name="asOf"/> (posted, not reversed by then).</summary>
    Task<IReadOnlyList<AgeingItemRow>> OpenItemsAtAsync(
        Guid companyId, ReportScope scope, string controlKind, DateOnly asOf, IReadOnlyCollection<Guid>? partyIds, CancellationToken cancellationToken);

    /// <summary>Σ (debit − credit) of the party rows per control account of <paramref name="controlKind"/> through <paramref name="asOf"/>.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> ControlBalancesAsync(Guid companyId, ReportScope scope, string controlKind, DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>Σ (debit − credit) of the party's rows on the control accounts before <paramref name="before"/>.</summary>
    Task<decimal> PartyBalanceBeforeAsync(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly before, CancellationToken cancellationToken);

    Task<long> PartyLineCountAsync(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<StatementLineRow>> PartyLinesAsync(Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<StatementAllocationRow>> PartyAllocationsAsync(
        Guid companyId, ReportScope scope, string controlKind, Guid partyId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<ReportParty?> PartyAsync(Guid companyId, Guid partyId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ReportParty>> PartiesAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>A party of the company (reference projection).</summary>
public sealed record ReportParty(Guid Id, string PartyType, string Code, string Name, string? Category, bool Active);

/// <summary>The company's ageing settings (P3-Q8); <see cref="Fallback"/> when a stored value could not be used.</summary>
public sealed record AgeingSettings(string Basis, IReadOnlyList<int> Buckets, bool Fallback);

public interface IAgeingSettings
{
    Task<AgeingSettings> GetAsync(Guid companyId, CancellationToken cancellationToken);
}

// ---- Shared rules -----------------------------------------------------------------------------------------------------

public static class SubledgerErrors
{
    public const string LedgerInvalid = "report.ledger_invalid";
    public const string GroupInvalid = "report.group_invalid";
    public const string BasisInvalid = "report.basis_invalid";
    public const string TypesInvalid = "report.types_invalid";
}

/// <summary>Receivable / payable ledgers of the ageing and the statements.</summary>
public static class SubledgerLedgers
{
    public const string Receivable = "receivable";
    public const string Payable = "payable";

    public static bool IsValid(string? ledger) => ledger is Receivable or Payable;

    /// <summary>The control kind of the ledger's accounts (<c>reporting.accounts.control_kind</c>).</summary>
    public static string ControlKind(string ledger) => ledger == Payable ? "Payable" : "Receivable";

    /// <summary>The ledger's natural open-item side (receivable debit, payable credit).</summary>
    public static string NaturalSide(string ledger) => ledger == Payable ? "Cr" : "Dr";

    /// <summary>+1 when a ledger balance (debit − credit) is shown as is (receivable), −1 when credit-positive (payable).</summary>
    public static decimal Sign(string ledger) => ledger == Payable ? -1m : 1m;
}

public static class AgeingBases
{
    public const string DueDate = "DueDate";
    public const string DocumentDate = "DocumentDate";

    public static bool IsValid(string? basis) => basis is DueDate or DocumentDate;
}

/// <summary>Ageing buckets from the setting (ascending positive day limits, 1–8 values) and the bucket of a day count.</summary>
public static class AgeingBuckets
{
    public static bool TryParse(string? text, out IReadOnlyList<int> limits)
    {
        limits = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        var values = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < 1 || (values.Count > 0 && v <= values[^1]))
            {
                return false;
            }

            values.Add(v);
        }

        if (values.Count is < 1 or > 8)
        {
            return false;
        }

        limits = values;
        return true;
    }

    /// <summary>Bucket labels: "Not due", "1-30", "31-60", …, "> last".</summary>
    public static IReadOnlyList<string> Labels(IReadOnlyList<int> limits)
    {
        var labels = new List<string> { "Not due" };
        var start = 1;
        foreach (var limit in limits)
        {
            labels.Add(string.Create(CultureInfo.InvariantCulture, $"{start}-{limit}"));
            start = limit + 1;
        }

        labels.Add(string.Create(CultureInfo.InvariantCulture, $"> {limits[^1]}"));
        return labels;
    }

    /// <summary>Index into <see cref="Labels"/> for <paramref name="days"/> past the basis date (≤ 0 = not due).</summary>
    public static int Index(IReadOnlyList<int> limits, int days)
    {
        if (days <= 0)
        {
            return 0;
        }

        for (var i = 0; i < limits.Count; i++)
        {
            if (days <= limits[i])
            {
                return i + 1;
            }
        }

        return limits.Count + 1;
    }
}

/// <summary>The C5 reports need the company's registers data (Z3): a company loaded before C5 answers 503 until its upgrade ran.</summary>
public static class RegistersGate
{
    public static void EnsureReady(ReportContext report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.Company.RegistersReadyAt is null)
        {
            throw new ReportNotReadyException();
        }
    }
}

// ---- Journal register and voucher register ----------------------------------------------------------------------------

public sealed record GetJournalRegister(
    DateOnly? From, DateOnly? To, IReadOnlyList<string>? Types, IReadOnlyList<string>? SourceModules, string? NumberFrom, string? NumberTo, IReadOnlyList<Guid>? UnitIds,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record GetVoucherRegister(
    DateOnly? From, DateOnly? To, IReadOnlyList<string>? VoucherTypes, IReadOnlyList<Guid>? BankAccountIds, string? Mode, Guid? PartyId, IReadOnlyList<Guid>? UnitIds,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record RegisterRowDto(
    Guid JournalId, string Number, string Type, string JournalClass, DateOnly Date, string? Narration, Guid HeaderUnitId, string? HeaderUnitCode, string SourceModule,
    string? SourceDocumentType, string? SourceDocumentId, DateTimeOffset PostedAt, string? PostedBy, string Status, string? ReversalOfNumber, string? ReversedByNumber,
    DateOnly? ReversedOn, decimal Debit, decimal Credit);

public sealed record JournalRegisterDto(DateOnly From, DateOnly To, PagedResult<RegisterRowDto> Journals, decimal TotalDebit, decimal TotalCredit, ReportMeta Meta);

public sealed record VoucherRowDto(
    Guid JournalId, string Number, string Type, DateOnly Date, string? Mode, Guid? BankAccountId, string? BankAccountName, Guid? CounterBankAccountId, string? CounterBankAccountName,
    string? InstrumentNo, DateOnly? InstrumentDate, string? Payee, Guid? PartyId, string? PartyName, decimal Amount, string? Narration, string Status, string? ReversedByNumber);

public sealed record VoucherTotalDto(Guid? BankAccountId, string? BankAccountName, string Type, long Count, decimal Amount);

public sealed record VoucherRegisterDto(
    DateOnly From, DateOnly To, PagedResult<VoucherRowDto> Vouchers, IReadOnlyList<VoucherTotalDto> Totals, decimal TotalReceipts, decimal TotalPayments, ReportMeta Meta);

public sealed class GetJournalRegisterValidator : AbstractValidator<GetJournalRegister>
{
    public GetJournalRegisterValidator()
    {
        RuleFor(q => q).Must(q => q.From.HasValue && q.To.HasValue).WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the date range (from and to).");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.Types).Must(t => t is null || t.All(x => RegisterTypes.Journal.Contains(x))).WithErrorCode(SubledgerErrors.TypesInvalid)
            .WithMessage($"Journal types are {string.Join(", ", RegisterTypes.Journal)}.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public sealed class GetVoucherRegisterValidator : AbstractValidator<GetVoucherRegister>
{
    public GetVoucherRegisterValidator()
    {
        RuleFor(q => q).Must(q => q.From.HasValue && q.To.HasValue).WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the date range (from and to).");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.VoucherTypes).Must(t => t is null || t.All(x => RegisterTypes.Voucher.Contains(x))).WithErrorCode(SubledgerErrors.TypesInvalid)
            .WithMessage($"Voucher types are {string.Join(", ", RegisterTypes.Voucher)}.");
        RuleFor(q => q.Mode).Must(m => m is null or "Bank" or "Cash").WithErrorCode(SubledgerErrors.TypesInvalid).WithMessage("Mode is Bank or Cash.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class RegisterTypes
{
    public static IReadOnlyList<string> Voucher { get; } = ["Receipt", "Payment", "Contra"];

    public static IReadOnlyList<string> Journal { get; } = ["General", "Reversal", "Receipt", "Payment", "Contra", "Opening", "Closing", "Auto"];
}

/// <summary>Shared services of the C5 reports.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SubledgerWorkspace(
    ReportGate gate, IReportReader reports, ISubledgerReader reader, IAgeingSettings ageing, IUserNameResolver users, IOptions<ReportingOptions> options)
{
    public ReportGate Gate => gate;

    public IReportReader Reports => reports;

    public ISubledgerReader Reader => reader;

    public IAgeingSettings Ageing => ageing;

    public int Cap => options.Value.InteractiveMaxRows;

    /// <summary>Opens the report (gate, scope, snapshot) and requires the registers data (Z3).</summary>
    public async Task<ReportContext> OpenAsync(IReadOnlyCollection<Guid>? unitIds, CancellationToken cancellationToken)
    {
        var report = await gate.OpenAsync(unitIds, cancellationToken);
        try
        {
            RegistersGate.EnsureReady(report);
            return report;
        }
        catch
        {
            await report.DisposeAsync();
            throw;
        }
    }

    public Task<IReadOnlyDictionary<string, string>> UserNamesAsync(Guid companyId, IEnumerable<Guid?> ids, CancellationToken cancellationToken) =>
        users.ResolveAsync(companyId, ids.Where(i => i is not null).Select(i => i!.Value.ToString()).Distinct(), cancellationToken);

    public static string Status(RegisterRow r) => r.ReversedByJournalId is null ? "Posted" : "Reversed";
}

public static class GetJournalRegisterHandler
{
    public static async Task<JournalRegisterDto> Handle(GetJournalRegister query, SubledgerWorkspace ws, CancellationToken cancellationToken)
    {
        await using var report = await ws.OpenAsync(query.UnitIds, cancellationToken);
        var filter = new RegisterFilter(query.From!.Value, query.To!.Value, false, query.Types, query.SourceModules, query.NumberFrom, query.NumberTo, null, null, null);
        var page = await ws.Reader.RegisterAsync(report.CompanyId, report.Scope, filter, PagingLimits.Skip(query.PageNumber, query.PageSize), query.PageSize, cancellationToken);
        if (page.Total > ws.Cap)
        {
            throw new ReportTooLargeException(page.Total, ws.Cap);
        }

        var units = await ws.Reports.UnitNamesAsync(page.Rows.Select(r => r.HeaderUnitId).Distinct().ToList(), cancellationToken);
        var users = await ws.UserNamesAsync(report.CompanyId, page.Rows.Select(r => r.PostedByUserId), cancellationToken);
        var rows = page.Rows.Select(r => new RegisterRowDto(r.JournalId, r.Number, r.Type, r.JournalClass, r.Date, r.Narration, r.HeaderUnitId,
            units.TryGetValue(r.HeaderUnitId, out var u) ? u.Code : null, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.PostedAt,
            r.PostedByUserId is { } p && users.TryGetValue(p.ToString(), out var name) ? name : null, SubledgerWorkspace.Status(r), r.ReversalOfNumber, r.ReversedByNumber,
            r.ReversedOn, r.Debit, r.Credit)).ToList();
        var meta = await ws.Gate.MetaAsync(report, false, cancellationToken);
        return new JournalRegisterDto(filter.From, filter.To, new PagedResult<RegisterRowDto>(rows, query.PageNumber, query.PageSize, page.Total), page.TotalDebit, page.TotalCredit, meta);
    }
}

public static class GetVoucherRegisterHandler
{
    public static async Task<VoucherRegisterDto> Handle(GetVoucherRegister query, SubledgerWorkspace ws, CancellationToken cancellationToken)
    {
        await using var report = await ws.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var filter = new RegisterFilter(query.From!.Value, query.To!.Value, true, query.VoucherTypes, null, null, null, query.BankAccountIds, query.Mode, query.PartyId);
        var page = await ws.Reader.RegisterAsync(company, report.Scope, filter, PagingLimits.Skip(query.PageNumber, query.PageSize), query.PageSize, cancellationToken);
        if (page.Total > ws.Cap)
        {
            throw new ReportTooLargeException(page.Total, ws.Cap);
        }

        var totals = await ws.Reader.VoucherTotalsAsync(company, report.Scope, filter, cancellationToken);
        var accounts = (await ws.Reports.AccountsAsync(company, cancellationToken)).ToDictionary(a => a.Id);
        var parties = await ws.Reader.PartiesAsync(company, cancellationToken);
        string? AccountName(Guid? id) => id is { } a && accounts.TryGetValue(a, out var x) ? $"{x.Code} {x.Name}" : null;
        var rows = page.Rows.Select(r => new VoucherRowDto(r.JournalId, r.Number, r.Type, r.Date, r.VoucherMode, r.BankAccountId, AccountName(r.BankAccountId), r.CounterBankAccountId,
            AccountName(r.CounterBankAccountId), r.InstrumentNo, r.InstrumentDate, r.Payee, r.PartyId, r.PartyId is { } p && parties.TryGetValue(p, out var party) ? party.Name : null,
            r.Debit, r.Narration, SubledgerWorkspace.Status(r), r.ReversedByNumber)).ToList();
        var totalDtos = totals.Select(t => new VoucherTotalDto(t.BankAccountId, AccountName(t.BankAccountId), t.Type, t.Count, t.Amount))
            .OrderBy(t => t.BankAccountName, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Type, StringComparer.Ordinal).ToList();
        var meta = await ws.Gate.MetaAsync(report, false, cancellationToken);
        return new VoucherRegisterDto(filter.From, filter.To, new PagedResult<VoucherRowDto>(rows, query.PageNumber, query.PageSize, page.Total), totalDtos,
            totals.Where(t => t.Type == "Receipt").Sum(t => t.Amount), totals.Where(t => t.Type == "Payment").Sum(t => t.Amount), meta);
    }
}

// ---- Transaction summary ----------------------------------------------------------------------------------------------

public sealed record GetTransactionSummary(DateOnly? From, DateOnly? To, string? GroupBy, string? ThenBy, IReadOnlyList<Guid>? AccountIds, IReadOnlyList<Guid>? UnitIds);

public sealed record SummaryRowDto(string? Key, string? Label, string? ThenKey, string? ThenLabel, long Lines, decimal Debit, decimal Credit, decimal Net);

public sealed record TransactionSummaryDto(DateOnly From, DateOnly To, string GroupBy, string? ThenBy, IReadOnlyList<SummaryRowDto> Rows, long Lines, decimal Debit, decimal Credit, ReportMeta Meta);

public static class SummaryDimensions
{
    public static IReadOnlyList<string> All { get; } = ["account", "journalType", "sourceModule", "period"];
}

public sealed class GetTransactionSummaryValidator : AbstractValidator<GetTransactionSummary>
{
    public GetTransactionSummaryValidator()
    {
        RuleFor(q => q).Must(q => q.From.HasValue && q.To.HasValue).WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the date range (from and to).");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.GroupBy).Must(g => g is not null && SummaryDimensions.All.Contains(g)).WithErrorCode(SubledgerErrors.GroupInvalid)
            .WithMessage($"Group by {string.Join(", ", SummaryDimensions.All)}.");
        RuleFor(q => q).Must(q => q.ThenBy is null || (SummaryDimensions.All.Contains(q.ThenBy) && q.ThenBy != q.GroupBy)).WithName("thenBy")
            .WithErrorCode(SubledgerErrors.GroupInvalid).WithMessage("The second grouping is another dimension of the same list.");
    }
}

public static class GetTransactionSummaryHandler
{
    public static async Task<TransactionSummaryDto> Handle(GetTransactionSummary query, SubledgerWorkspace ws, CancellationToken cancellationToken)
    {
        await using var report = await ws.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var rows = await ws.Reader.SummaryAsync(company, report.Scope, query.From!.Value, query.To!.Value, query.GroupBy!, query.ThenBy, query.AccountIds, cancellationToken);
        var accounts = (await ws.Reports.AccountsAsync(company, cancellationToken)).ToDictionary(a => a.Id.ToString());
        var periods = (await ws.Reports.PeriodsAsync(company, cancellationToken)).ToDictionary(p => p.Id.ToString());
        string? Label(string dimension, string? key) => key is null ? null : dimension switch
        {
            "account" => accounts.TryGetValue(key, out var a) ? $"{a.Code} {a.Name}" : "Account not yet synchronised",
            "period" => periods.TryGetValue(key, out var p) ? p.Name : "Period not yet synchronised",
            _ => key,
        };

        var dto = rows.Select(r => new SummaryRowDto(r.Key1, Label(query.GroupBy!, r.Key1), r.Key2, query.ThenBy is null ? null : Label(query.ThenBy, r.Key2), r.Lines, r.Debit, r.Credit,
                r.Debit - r.Credit))
            .OrderBy(r => r.Label, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.ThenLabel, StringComparer.OrdinalIgnoreCase).ToList();
        var meta = await ws.Gate.MetaAsync(report, query.GroupBy == "account" && rows.Any(r => r.Key1 is not null && !accounts.ContainsKey(r.Key1)), cancellationToken);
        return new TransactionSummaryDto(query.From.Value, query.To.Value, query.GroupBy!, query.ThenBy, dto, rows.Sum(r => r.Lines), rows.Sum(r => r.Debit), rows.Sum(r => r.Credit), meta);
    }
}

// ---- Ageing -----------------------------------------------------------------------------------------------------------

public sealed record GetAgeing(
    string? Ledger, DateOnly? AsOf, string? Basis, string? GroupBy, IReadOnlyList<Guid>? PartyIds, IReadOnlyList<string>? Categories, IReadOnlyList<Guid>? UnitIds, bool IncludeItems);

public sealed record AgeingItemDto(
    Guid Id, string JournalNumber, string Kind, string? DocumentRef, DateOnly DocumentDate, DateOnly DueDate, int Days, string Bucket, decimal OpenAmount, bool Unallocated);

public sealed record AgeingRowDto(
    string Key, string Label, string? Category, IReadOnlyList<decimal> Buckets, decimal Aged, decimal Unallocated, decimal Balance, IReadOnlyList<AgeingItemDto>? Items);

/// <summary>Open items against the ledger of one control account at the date (Z7): a difference is flagged, never plugged.</summary>
public sealed record AgeingReconciliationDto(Guid LedgerAccountId, string? AccountCode, string? AccountName, decimal OpenItems, decimal LedgerBalance, decimal Difference, bool Flagged);

public sealed record AgeingDto(
    string Ledger, DateOnly AsOf, string Basis, string GroupBy, IReadOnlyList<string> BucketLabels, IReadOnlyList<AgeingRowDto> Rows, AgeingRowDto Totals,
    IReadOnlyList<AgeingReconciliationDto> Reconciliation, bool? OpenItemsConsistent, bool SettingsFallback, ReportMeta Meta);

public sealed class GetAgeingValidator : AbstractValidator<GetAgeing>
{
    public GetAgeingValidator()
    {
        RuleFor(q => q.Ledger).Must(SubledgerLedgers.IsValid).WithErrorCode(SubledgerErrors.LedgerInvalid).WithMessage("Ledger is 'receivable' or 'payable'.");
        RuleFor(q => q.Basis).Must(b => b is null || AgeingBases.IsValid(b)).WithErrorCode(SubledgerErrors.BasisInvalid).WithMessage("Basis is DueDate or DocumentDate.");
        RuleFor(q => q.GroupBy).Must(g => g is null or "party" or "category" or "branch").WithErrorCode(SubledgerErrors.GroupInvalid).WithMessage("Group by party, category or branch.");
    }
}

/// <summary>Ageing arithmetic shared by the ageing report and the party statement (C5 plan §2.3).</summary>
public static class AgeingCalculator
{
    public static (int Days, int Bucket) Age(AgeingItemRow item, DateOnly asOf, string basis, IReadOnlyList<int> limits)
    {
        ArgumentNullException.ThrowIfNull(item);
        var from = basis == AgeingBases.DocumentDate ? item.DocumentDate : item.DueDate;
        var days = asOf.DayNumber - from.DayNumber;
        return (days, AgeingBuckets.Index(limits, days));
    }

    /// <summary>The ledger-signed amount of an item: natural side positive, the other side negative (unallocated).</summary>
    public static decimal Signed(AgeingItemRow item, string ledger) => item.Side == SubledgerLedgers.NaturalSide(ledger) ? item.OpenAtDate : -item.OpenAtDate;
}

public static class GetAgeingHandler
{
    public static async Task<AgeingDto> Handle(GetAgeing query, SubledgerWorkspace ws, TimeProvider time, CancellationToken cancellationToken)
    {
        var ledger = query.Ledger!;
        await using var report = await ws.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var asOf = query.AsOf ?? today;
        var settings = await ws.Ageing.GetAsync(company, cancellationToken);
        var basis = query.Basis ?? settings.Basis;
        var labels = AgeingBuckets.Labels(settings.Buckets);
        var controlKind = SubledgerLedgers.ControlKind(ledger);
        var items = (await ws.Reader.OpenItemsAtAsync(company, report.Scope, controlKind, asOf, query.PartyIds, cancellationToken)).Where(i => i.OpenAtDate != 0).ToList();
        var parties = await ws.Reader.PartiesAsync(company, cancellationToken);
        if (query.Categories is { Count: > 0 } categories)
        {
            items = items.Where(i => parties.TryGetValue(i.PartyId, out var p) && p.Category is not null && categories.Contains(p.Category, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        if (query.IncludeItems && items.Count > ws.Cap)
        {
            throw new ReportTooLargeException(items.Count, ws.Cap);
        }

        var groupBy = query.GroupBy ?? "party";
        var units = groupBy == "branch" ? await ws.Reports.UnitNamesAsync(items.Select(i => i.UnitId).Distinct().ToList(), cancellationToken) : null;
        (string Key, string Label, string? Category) GroupOf(AgeingItemRow i)
        {
            var party = parties.GetValueOrDefault(i.PartyId);
            return groupBy switch
            {
                "category" => (party?.Category ?? "-", party?.Category ?? "No category", party?.Category),
                "branch" => (i.UnitId.ToString(), units!.TryGetValue(i.UnitId, out var u) ? $"{u.Code} {u.Name}" : "Branch not yet synchronised", null),
                _ => (i.PartyId.ToString(), party is null ? "Party not yet synchronised" : $"{party.Code} {party.Name}", party?.Category),
            };
        }

        AgeingRowDto Row(string key, string label, string? category, IReadOnlyList<AgeingItemRow> group)
        {
            var buckets = new decimal[labels.Count];
            var unallocated = 0m;
            var list = new List<AgeingItemDto>();
            foreach (var item in group)
            {
                var (days, bucket) = AgeingCalculator.Age(item, asOf, basis, settings.Buckets);
                var natural = item.Side == SubledgerLedgers.NaturalSide(ledger);
                if (natural)
                {
                    buckets[bucket] += item.OpenAtDate;
                }
                else
                {
                    unallocated += item.OpenAtDate;
                }

                list.Add(new AgeingItemDto(item.Id, item.JournalNumber, item.Kind, item.DocumentRef, item.DocumentDate, item.DueDate, days, natural ? labels[bucket] : "Unallocated",
                    item.OpenAtDate, !natural));
            }

            var aged = buckets.Sum();
            return new AgeingRowDto(key, label, category, buckets, aged, unallocated, aged - unallocated,
                query.IncludeItems ? list.OrderBy(i => i.DueDate).ThenBy(i => i.JournalNumber, StringComparer.Ordinal).ToList() : null);
        }

        var rows = items.GroupBy(GroupOf).Select(g => Row(g.Key.Key, g.Key.Label, g.Key.Category, g.ToList()))
            .OrderBy(r => r.Label, StringComparer.OrdinalIgnoreCase).ToList();
        var totals = Row("total", "Total", null, items) with { Items = null };

        // Reconciliation per control account (Z7): open items at the date vs the ledger balance of the party rows.
        var accounts = (await ws.Reports.AccountsAsync(company, cancellationToken)).ToDictionary(a => a.Id);
        var balances = await ws.Reader.ControlBalancesAsync(company, report.Scope, controlKind, asOf, cancellationToken);
        var sign = SubledgerLedgers.Sign(ledger);
        var perAccount = items.Where(i => query.PartyIds is null && query.Categories is null).GroupBy(i => i.LedgerAccountId).ToDictionary(g => g.Key, g => g.Sum(i => AgeingCalculator.Signed(i, ledger)));
        var reconciliation = query.PartyIds is null && query.Categories is null
            ? balances.Keys.Union(perAccount.Keys).Select(id =>
            {
                var open = perAccount.GetValueOrDefault(id);
                var ledgerBalance = balances.GetValueOrDefault(id) * sign;
                var account = accounts.GetValueOrDefault(id);
                return new AgeingReconciliationDto(id, account?.Code, account?.Name, open, ledgerBalance, ledgerBalance - open, ledgerBalance != open);
            }).OrderBy(r => r.AccountCode, StringComparer.OrdinalIgnoreCase).ToList()
            : [];

        // Built-in consistency check (C5 plan §2.2): at today's date the history gives the projected open amounts.
        bool? consistent = asOf >= today ? items.Where(i => i.Status != "Reversed").All(i => i.OpenAtDate == i.OpenNow) : null;
        var meta = await ws.Gate.MetaAsync(report, items.Any(i => !parties.ContainsKey(i.PartyId)), cancellationToken);
        return new AgeingDto(ledger, asOf, basis, groupBy, labels, rows, totals, reconciliation, consistent, settings.Fallback, meta);
    }
}

// ---- Party statement --------------------------------------------------------------------------------------------------

public sealed record GetPartyStatement(Guid PartyId, DateOnly? From, DateOnly? To, string? Ledger, IReadOnlyList<Guid>? UnitIds);

public sealed record StatementTransactionDto(
    DateOnly Date, Guid JournalId, string JournalNumber, string JournalType, string? DocumentRef, string Description, Guid UnitId, decimal Debit, decimal Credit, decimal Balance);

public sealed record StatementAllocationDto(
    Guid Id, DateOnly AllocatedOn, DateOnly? ReversedOn, decimal Amount, string Source, string DebitJournalNumber, string? DebitDocumentRef, string CreditJournalNumber,
    string? CreditDocumentRef);

public sealed record PartyStatementDto(
    Guid PartyId, string PartyCode, string PartyName, string PartyType, string Ledger, DateOnly From, DateOnly To, decimal OpeningBalance,
    IReadOnlyList<StatementTransactionDto> Transactions, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance, IReadOnlyList<StatementAllocationDto> Allocations,
    IReadOnlyList<string> BucketLabels, IReadOnlyList<AgeingItemDto> OpenItems, decimal OpenItemsTotal, decimal Difference, bool Flagged, bool SettingsFallback, ReportMeta Meta);

public sealed class GetPartyStatementValidator : AbstractValidator<GetPartyStatement>
{
    public GetPartyStatementValidator()
    {
        RuleFor(q => q.PartyId).NotEmpty();
        RuleFor(q => q).Must(q => q.From.HasValue && q.To.HasValue).WithName("from").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the date range (from and to).");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("to").WithErrorCode(ReportErrors.RangeInvalid).WithMessage("The end date must not be before the start date.");
        RuleFor(q => q.Ledger).Must(SubledgerLedgers.IsValid).WithErrorCode(SubledgerErrors.LedgerInvalid).WithMessage("Ledger is 'receivable' or 'payable'.");
    }
}

public static class GetPartyStatementHandler
{
    /// <summary>
    /// The party's statement for one ledger: balances signed as the ledger shows them (receivable debit-positive, payable
    /// credit-positive); open items at the end date aged with the company's settings; closing vs open items flagged (Z7).
    /// </summary>
    public static async Task<PartyStatementDto> Handle(GetPartyStatement query, SubledgerWorkspace ws, CancellationToken cancellationToken)
    {
        await using var report = await ws.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var party = await ws.Reader.PartyAsync(company, query.PartyId, cancellationToken) ?? throw new NotFoundException("Party", query.PartyId);
        var ledger = query.Ledger!; // from the route: receivables or payables (each with its own permission – Z8, Z10)

        var from = query.From!.Value;
        var to = query.To!.Value;
        var kind = SubledgerLedgers.ControlKind(ledger);
        var sign = SubledgerLedgers.Sign(ledger);
        var count = await ws.Reader.PartyLineCountAsync(company, report.Scope, kind, party.Id, from, to, cancellationToken);
        if (count > ws.Cap)
        {
            throw new ReportTooLargeException(count, ws.Cap);
        }

        var opening = await ws.Reader.PartyBalanceBeforeAsync(company, report.Scope, kind, party.Id, from, cancellationToken) * sign;
        var running = opening;
        var transactions = new List<StatementTransactionDto>();
        foreach (var l in await ws.Reader.PartyLinesAsync(company, report.Scope, kind, party.Id, from, to, cancellationToken))
        {
            running += (l.Debit - l.Credit) * sign;
            transactions.Add(new StatementTransactionDto(l.PostingDate, l.JournalId, l.JournalNumber, l.JournalType, l.DocumentRef, l.Description, l.UnitId, l.Debit, l.Credit, running));
        }

        var allocations = (await ws.Reader.PartyAllocationsAsync(company, report.Scope, kind, party.Id, from, to, cancellationToken))
            .Select(a => new StatementAllocationDto(a.Id, a.AllocatedOn, a.ReversedOn, a.Amount, a.Source, a.DebitJournalNumber, a.DebitDocumentRef, a.CreditJournalNumber, a.CreditDocumentRef))
            .ToList();
        var settings = await ws.Ageing.GetAsync(company, cancellationToken);
        var labels = AgeingBuckets.Labels(settings.Buckets);
        var open = (await ws.Reader.OpenItemsAtAsync(company, report.Scope, kind, to, [party.Id], cancellationToken)).Where(i => i.OpenAtDate != 0).ToList();
        var openDtos = open.Select(i =>
        {
            var (days, bucket) = AgeingCalculator.Age(i, to, settings.Basis, settings.Buckets);
            var natural = i.Side == SubledgerLedgers.NaturalSide(ledger);
            return new AgeingItemDto(i.Id, i.JournalNumber, i.Kind, i.DocumentRef, i.DocumentDate, i.DueDate, days, natural ? labels[bucket] : "Unallocated", i.OpenAtDate, !natural);
        }).OrderBy(i => i.DueDate).ThenBy(i => i.JournalNumber, StringComparer.Ordinal).ToList();
        var openTotal = open.Sum(i => AgeingCalculator.Signed(i, ledger));
        var meta = await ws.Gate.MetaAsync(report, false, cancellationToken);
        return new PartyStatementDto(party.Id, party.Code, party.Name, party.PartyType, ledger, from, to, opening, transactions, transactions.Sum(t => t.Debit),
            transactions.Sum(t => t.Credit), running, allocations, labels, openDtos, openTotal, running - openTotal, running != openTotal, settings.Fallback, meta);
    }
}
