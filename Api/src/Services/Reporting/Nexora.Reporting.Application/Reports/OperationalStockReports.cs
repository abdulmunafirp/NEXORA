using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.Reporting.Application.Reports;

// Phase 4 C12b operational reports (OperationalReports.md §2.5–§2.8): stock summary, stock ledger, karigar metal balances (with the
// entries drill-down) and board-rate history. Each equals its Inventory / Purchasing source for the same parameters (OP-R12); value
// columns are null without inventory.cost.view (meta.costHidden). Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>Group keys of the stock summary.</summary>
public static class StockSummaryGroups
{
    public const string Branch = "branch";
    public const string Location = "location";
    public const string MainCategory = "mainCategory";
    public const string Category = "category";
    public const string Purity = "purity";

    public static IReadOnlyList<string> All { get; } = [Branch, Location, MainCategory, Category, Purity];

    /// <summary>Default order: branch → location → category → purity.</summary>
    public static IReadOnlyList<string> Default { get; } = [Branch, Location, Category, Purity];

    /// <summary>Label of the categories without a main category.</summary>
    public const string NotGrouped = "Not grouped";

    public static bool IsValid(IReadOnlyList<string>? keys) => keys is null || (keys.All(k => All.Contains(k)) && keys.Distinct(StringComparer.Ordinal).Count() == keys.Count);
}

/// <summary>The longest board-rate history range (days).</summary>
public static class StockReportLimits
{
    public const int MaxHistoryDays = 366;
}

// ---- Stock summary ----------------------------------------------------------------------------------------------------

public sealed record GetStockSummary(
    DateOnly? AsOf, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<Guid>? LocationIds, IReadOnlyList<Guid>? MainCategoryIds, IReadOnlyList<Guid>? CategoryIds,
    IReadOnlyList<Guid>? PurityIds,
    IReadOnlyList<string>? GroupBy, bool IncludeZero, bool CostView);

public sealed record StockSummaryFilter(
    DateOnly AsOf, IReadOnlyCollection<Guid>? LocationIds, IReadOnlyCollection<Guid>? CategoryIds, IReadOnlyCollection<Guid>? PurityIds, IReadOnlyList<string> GroupBy,
    bool IncludeZero);

/// <summary>A group of the stock summary: the chosen keys are set, the others null; <see cref="Value"/> null without the cost permission. The main category's
/// code and name are also given when the rows are grouped by category.</summary>
public sealed record StockSummaryRowDto(
    Guid? UnitId, string? UnitCode, Guid? LocationId, string? LocationCode, string? LocationName, Guid? CategoryId, string? CategoryCode, string? CategoryName,
    Guid? PurityId, string? PurityCode, long Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal? Value, Guid? MainCategoryId,
    string? MainCategoryCode, string? MainCategoryName, int? MainCategorySortOrder);

/// <summary>A sub-total (per value of the first group key) or the grand total (<see cref="Id"/> null, label "Total").</summary>
public sealed record StockSummaryTotalDto(Guid? Id, string Label, long Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal? Value);

public sealed record StockSummaryDto(
    DateOnly AsOf, IReadOnlyList<string> GroupBy, IReadOnlyList<StockSummaryRowDto> Rows, IReadOnlyList<StockSummaryTotalDto> Subtotals, StockSummaryTotalDto Total,
    OperationalReportMeta Meta);

public sealed class GetStockSummaryValidator : AbstractValidator<GetStockSummary>
{
    public GetStockSummaryValidator() =>
        RuleFor(q => q.GroupBy).Must(StockSummaryGroups.IsValid).WithErrorCode(OperationalReportErrors.ParameterInvalid)
            .WithMessage($"Group by any of {string.Join(", ", StockSummaryGroups.All)}, each once.");
}

public static class GetStockSummaryHandler
{
    public static async Task<StockSummaryDto> Handle(GetStockSummary query, OperationalReportGate gate, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var asOf = query.AsOf ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var groups = query.GroupBy is { Count: > 0 } g ? g : StockSummaryGroups.Default;
        var filter = new StockSummaryFilter(asOf, Ids(query.LocationIds), await gate.CategoryFilterAsync(report, query.MainCategoryIds, query.CategoryIds, cancellationToken),
            Ids(query.PurityIds), groups, query.IncludeZero);
        var rows = await gate.Reader.StockSummaryAsync(report.CompanyId, report.Scope, filter, cancellationToken);
        gate.EnsureWithinCap(rows.Count);
        var codes = await gate.UnitCodesAsync(rows.Where(r => r.UnitId is not null).Select(r => r.UnitId!.Value), cancellationToken);
        var shown = rows.Select(r => r with { UnitCode = r.UnitId is { } u ? codes.GetValueOrDefault(u) : null, Value = query.CostView ? r.Value : null })
            .OrderBy(r => StockSummaryOrder.Key(r, groups), StringComparer.Ordinal).ToList();
        var meta = await gate.MetaAsync(report, cancellationToken);
        return new StockSummaryDto(asOf, groups, shown, StockSummaryOrder.Subtotals(shown, groups[0], query.CostView), StockSummaryOrder.Total(shown, query.CostView),
            meta with { CostHidden = !query.CostView });
    }

    internal static IReadOnlyCollection<Guid>? Ids(IReadOnlyList<Guid>? ids) => ids is { Count: > 0 } ? ids : null;
}

/// <summary>Row order and totals of the stock summary.</summary>
public static class StockSummaryOrder
{
    /// <summary>Sort key: the codes of the chosen groups in their order; main categories by their display order, not grouped last.</summary>
    public static string Key(StockSummaryRowDto row, IReadOnlyList<string> groups)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(groups);
        return string.Join('\u0001', groups.Select(g => g == StockSummaryGroups.MainCategory ? MainKey(row) : Label(row, g)));
    }

    // The sign bit is turned so that negative orders sort before positive ones as text.
    private static string MainKey(StockSummaryRowDto row) =>
        row.MainCategoryId is null ? "2" : $"1{(uint)(row.MainCategorySortOrder ?? 0) ^ 0x80000000u:D10}{row.MainCategoryCode}";

    public static string Label(StockSummaryRowDto row, string group)
    {
        ArgumentNullException.ThrowIfNull(row);
        return group switch
        {
            StockSummaryGroups.Branch => row.UnitCode ?? row.UnitId?.ToString() ?? string.Empty,
            StockSummaryGroups.Location => row.LocationCode ?? row.LocationId?.ToString() ?? string.Empty,
            StockSummaryGroups.MainCategory => row.MainCategoryName ?? row.MainCategoryId?.ToString() ?? StockSummaryGroups.NotGrouped,
            StockSummaryGroups.Category => row.CategoryCode ?? row.CategoryId?.ToString() ?? string.Empty,
            _ => row.PurityCode ?? row.PurityId?.ToString() ?? string.Empty,
        };
    }

    public static Guid? Id(StockSummaryRowDto row, string group)
    {
        ArgumentNullException.ThrowIfNull(row);
        return group switch
        {
            StockSummaryGroups.Branch => row.UnitId,
            StockSummaryGroups.Location => row.LocationId,
            StockSummaryGroups.MainCategory => row.MainCategoryId,
            StockSummaryGroups.Category => row.CategoryId,
            _ => row.PurityId,
        };
    }

    public static IReadOnlyList<StockSummaryTotalDto> Subtotals(IReadOnlyList<StockSummaryRowDto> rows, string group, bool costView) =>
        [.. rows.GroupBy(r => Id(r, group)).Select(g => Sum(g.ToList(), g.Key, Label(g.First(), group), costView))];

    public static StockSummaryTotalDto Total(IReadOnlyList<StockSummaryRowDto> rows, bool costView) => Sum(rows, null, "Total", costView);

    private static StockSummaryTotalDto Sum(IReadOnlyList<StockSummaryRowDto> rows, Guid? id, string label, bool costView) =>
        new(id, label, rows.Sum(r => r.Pieces), rows.Sum(r => r.GrossWeight), rows.Sum(r => r.NetWeight), rows.Sum(r => r.FineWeight),
            costView ? rows.Sum(r => r.Value ?? 0m) : null);
}

// ---- Stock ledger -----------------------------------------------------------------------------------------------------

public sealed record GetStockLedger(
    DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<Guid>? LocationIds, IReadOnlyList<Guid>? MainCategoryIds, IReadOnlyList<Guid>? CategoryIds,
    IReadOnlyList<Guid>? PurityIds,
    string? Tag, string? Lot, IReadOnlyList<string>? MovementTypes, bool CostView, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record StockLedgerFilter(
    DateOnly From, DateOnly To, IReadOnlyCollection<Guid>? LocationIds, IReadOnlyCollection<Guid>? CategoryIds, IReadOnlyCollection<Guid>? PurityIds, string? Tag,
    string? Lot, IReadOnlyCollection<string>? MovementTypes);

public sealed record StockLedgerBalanceDto(long Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal? Value)
{
    public static StockLedgerBalanceDto Zero { get; } = new(0, 0, 0, 0, 0);

    public StockLedgerBalanceDto Plus(StockLedgerBalanceDto other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Pieces + other.Pieces, GrossWeight + other.GrossWeight, NetWeight + other.NetWeight, FineWeight + other.FineWeight,
            Value is null || other.Value is null ? null : Value + other.Value);
    }

    public StockLedgerBalanceDto WithoutValue() => this with { Value = null };
}

/// <summary>One leg of a movement into (+) or out of (−) the selection, with the running balance after it.</summary>
public sealed record StockLedgerRowDto(
    Guid MovementId, DateOnly Date, DateTimeOffset OccurredAt, Guid DocumentId, string DocumentType, string DocumentNumber, int LineNo, string MovementType,
    Guid UnitId, string? UnitCode, string? TagNumber, string? LotNumber, Guid CategoryId, string? CategoryCode, Guid PurityId, string? PurityCode,
    Guid? FromLocationId, string? FromLocationCode, Guid? ToLocationId, string? ToLocationCode, int Direction, long Pieces, decimal GrossWeight, decimal NetWeight,
    decimal FineWeight, decimal? Value, long RunningPieces, decimal RunningGross, decimal RunningNet, decimal RunningFine, decimal? RunningValue,
    string? MainCategoryName);

/// <summary>What the reader answers: opening, the number and sum of the legs in the range, and one page of them.</summary>
public sealed record StockLedgerSlice(StockLedgerBalanceDto Opening, long Rows, StockLedgerBalanceDto Movement, IReadOnlyList<StockLedgerRowDto> Page);

public sealed record StockLedgerDto(
    DateOnly From, DateOnly To, StockLedgerBalanceDto Opening, PagedResult<StockLedgerRowDto> Rows, StockLedgerBalanceDto Closing, OperationalReportMeta Meta);

public sealed class GetStockLedgerValidator : AbstractValidator<GetStockLedger>
{
    public GetStockLedgerValidator()
    {
        OperationalRules.Range(this, q => q.From, q => q.To);
        RuleFor(q => q).Must(q => string.IsNullOrWhiteSpace(q.Tag) || string.IsNullOrWhiteSpace(q.Lot)).WithName("tag").WithErrorCode(OperationalReportErrors.ParameterInvalid)
            .WithMessage("Give a tag or a lot, not both.");
        RuleFor(q => q.Tag).MaximumLength(40);
        RuleFor(q => q.Lot).MaximumLength(40);
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class GetStockLedgerHandler
{
    public static async Task<StockLedgerDto> Handle(GetStockLedger query, OperationalReportGate gate, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var filter = new StockLedgerFilter(query.From!.Value, query.To!.Value, GetStockSummaryHandler.Ids(query.LocationIds),
            await gate.CategoryFilterAsync(report, query.MainCategoryIds, query.CategoryIds, cancellationToken),
            GetStockSummaryHandler.Ids(query.PurityIds), Text(query.Tag), Text(query.Lot), query.MovementTypes is { Count: > 0 } t ? t : null);
        var slice = await gate.Reader.StockLedgerAsync(report.CompanyId, report.Scope, filter, PagingLimits.Skip(query.PageNumber, query.PageSize), query.PageSize,
            cancellationToken);
        gate.EnsureWithinCap(slice.Rows);
        var codes = await gate.UnitCodesAsync(slice.Page.Select(r => r.UnitId), cancellationToken);
        var rows = slice.Page.Select(r => query.CostView
            ? r with { UnitCode = codes.GetValueOrDefault(r.UnitId) }
            : r with { UnitCode = codes.GetValueOrDefault(r.UnitId), Value = null, RunningValue = null }).ToList();
        var closing = slice.Opening.Plus(slice.Movement);
        var meta = await gate.MetaAsync(report, cancellationToken);
        return new StockLedgerDto(filter.From, filter.To, query.CostView ? slice.Opening : slice.Opening.WithoutValue(),
            new PagedResult<StockLedgerRowDto>(rows, query.PageNumber, query.PageSize, slice.Rows), query.CostView ? closing : closing.WithoutValue(),
            meta with { CostHidden = !query.CostView });
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

// ---- Karigar metal balances -------------------------------------------------------------------------------------------

public sealed record GetKarigarMetal(DateOnly? AsOf, IReadOnlyList<Guid>? UnitIds, Guid? PartyId, IReadOnlyList<Guid>? MetalIds, bool IncludeZero);

/// <summary>
/// A karigar's balance of one metal: fine balance (Dr = metal with the karigar, Cr = metal owed to the karigar), owed fine (Σ per branch
/// of max(−balance, 0)), owed value, and the FIFO ageing of the Dr balance (credits consume the oldest debits; age = as-of − entry date).
/// </summary>
public sealed record KarigarMetalRowDto(
    Guid PartyId, string? PartyCode, string? PartyName, Guid MetalId, string? MetalCode, decimal FineBalance, string Side, decimal OwedFine, decimal OwedValue,
    IReadOnlyList<decimal> Buckets, DateOnly? OldestOpenIssue, int? OldestOpenDays);

/// <summary>Totals per metal: Σ fine balance, Σ Dr balances per branch (= Σ open debits, never netted with metal owed by another branch), Σ owed fine, Σ owed value, buckets.</summary>
public sealed record KarigarMetalTotalDto(
    Guid MetalId, string? MetalCode, decimal FineBalance, decimal DrBalance, decimal OwedFine, decimal OwedValue, IReadOnlyList<decimal> Buckets, int? OldestOpenDays);

public sealed record KarigarMetalDto(
    DateOnly AsOf, IReadOnlyList<string> BucketLabels, IReadOnlyList<KarigarMetalRowDto> Rows, IReadOnlyList<KarigarMetalTotalDto> Totals, OperationalReportMeta Meta);

public static class GetKarigarMetalHandler
{
    public static async Task<KarigarMetalDto> Handle(GetKarigarMetal query, OperationalReportGate gate, IAgeingSettings ageing, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var asOf = query.AsOf ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var limits = (await ageing.GetAsync(report.CompanyId, cancellationToken)).Buckets;
        var entries = await gate.Reader.KarigarEntriesAsync(report.CompanyId, report.Scope, null, asOf, query.PartyId, GetStockSummaryHandler.Ids(query.MetalIds),
            cancellationToken);
        var balances = await KarigarBalances.BuildAsync(gate.Reader, report.CompanyId, entries, asOf, limits, query.IncludeZero, cancellationToken);
        gate.EnsureWithinCap(balances.Rows.Count);
        return new KarigarMetalDto(asOf, KarigarBalances.Labels(limits), balances.Rows, balances.Totals, await gate.MetaAsync(report, cancellationToken));
    }
}

/// <summary>The karigar balance arithmetic shared by the report and the dashboard's <c>metalWithKarigars</c> widget.</summary>
public static class KarigarBalances
{
    public const string Debit = "Dr";
    public const string Credit = "Cr";

    public sealed record Result(IReadOnlyList<KarigarMetalRowDto> Rows, IReadOnlyList<KarigarMetalTotalDto> Totals);

    /// <summary>Bucket labels: "0" (issued on the as-of date), then the ranges of <c>reports.ageing.buckets</c>, then the last open range.</summary>
    public static IReadOnlyList<string> Labels(IReadOnlyList<int> limits)
    {
        var labels = AgeingBuckets.Labels(limits).ToList();
        labels[0] = "0";
        return labels;
    }

    public static async Task<Result> BuildAsync(
        IOperationalReportReader reader, Guid companyId, IReadOnlyList<KarigarEntryRow> entries, DateOnly asOf, IReadOnlyList<int> limits, bool includeZero,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(entries);
        var parties = await reader.PartiesAsync(companyId, [.. entries.Select(e => e.PartyId).Distinct()], cancellationToken);
        var metals = (await reader.InventoryReferenceAsync(companyId, cancellationToken)).Metals.ToDictionary(m => m.Id, m => m.Code);
        var rows = entries.GroupBy(e => (e.PartyId, e.MetalId))
            .Select(g => Row(g.Key.PartyId, g.Key.MetalId, g.ToList(), asOf, limits, parties, metals))
            .Where(r => includeZero || r.FineBalance != 0 || r.OwedFine != 0 || r.OwedValue != 0)
            .OrderBy(r => r.PartyName ?? r.PartyId.ToString(), StringComparer.OrdinalIgnoreCase).ThenBy(r => r.MetalCode, StringComparer.Ordinal).ToList();
        return new Result(rows, Totals(rows, limits.Count + 1));
    }

    private static KarigarMetalRowDto Row(
        Guid partyId, Guid metalId, IReadOnlyList<KarigarEntryRow> entries, DateOnly asOf, IReadOnlyList<int> limits,
        IReadOnlyDictionary<Guid, (string Code, string Name)> parties, IReadOnlyDictionary<Guid, string> metals)
    {
        var buckets = new decimal[limits.Count + 1];
        DateOnly? oldest = null;
        var owedFine = 0m;
        foreach (var branch in entries.GroupBy(e => e.UnitId))
        {
            var balance = branch.Sum(e => e.DebitWeight - e.CreditWeight);
            owedFine += Math.Max(-balance, 0m);
            foreach (var (date, weight) in OpenDebits(branch))
            {
                buckets[AgeingBuckets.Index(limits, asOf.DayNumber - date.DayNumber)] += weight;
                oldest = oldest is null || date < oldest ? date : oldest;
            }
        }

        var fine = entries.Sum(e => e.DebitWeight - e.CreditWeight);
        var party = parties.TryGetValue(partyId, out var p) ? p : default;
        return new KarigarMetalRowDto(partyId, party.Code, party.Name, metalId, metals.GetValueOrDefault(metalId), fine, fine > 0 ? Debit : fine < 0 ? Credit : string.Empty,
            owedFine, entries.Sum(e => e.OwedValueChange), buckets, oldest, oldest is { } o ? asOf.DayNumber - o.DayNumber : null);
    }

    /// <summary>FIFO: credits consume the oldest debits first; what remains of each debit is open (one branch, one karigar, one metal).</summary>
    public static IReadOnlyList<(DateOnly Date, decimal Weight)> OpenDebits(IEnumerable<KarigarEntryRow> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var open = new List<(DateOnly Date, decimal Weight)>();
        var credit = 0m;
        foreach (var entry in entries.OrderBy(e => e.EntryDate).ThenBy(e => e.CreatedAt).ThenBy(e => e.EntryId))
        {
            if (entry.DebitWeight > 0)
            {
                open.Add((entry.EntryDate, entry.DebitWeight));
            }

            credit += entry.CreditWeight;
            while (credit > 0 && open.Count > 0)
            {
                var used = Math.Min(credit, open[0].Weight);
                credit -= used;
                open[0] = (open[0].Date, open[0].Weight - used);
                if (open[0].Weight == 0)
                {
                    open.RemoveAt(0);
                }
            }
        }

        return open;
    }

    private static List<KarigarMetalTotalDto> Totals(IReadOnlyList<KarigarMetalRowDto> rows, int bucketCount) =>
        [.. rows.GroupBy(r => r.MetalId).Select(g => new KarigarMetalTotalDto(g.Key, g.First().MetalCode, g.Sum(r => r.FineBalance), g.Sum(r => r.Buckets.Sum()),
            g.Sum(r => r.OwedFine), g.Sum(r => r.OwedValue), [.. Enumerable.Range(0, bucketCount).Select(i => g.Sum(r => r.Buckets[i]))], g.Max(r => r.OldestOpenDays)))
            .OrderBy(t => t.MetalCode, StringComparer.Ordinal)];
}

// ---- Karigar entries (drill-down) -------------------------------------------------------------------------------------

public sealed record GetKarigarEntries(Guid PartyId, DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<Guid>? MetalIds);

public sealed record KarigarEntryDto(
    Guid EntryId, DateOnly Date, string DocumentType, Guid DocumentId, string DocumentNumber, Guid UnitId, string? UnitCode, decimal Debit, decimal Credit,
    decimal Balance, decimal OwedValueChange);

/// <summary>One metal of the drawer: balance before the range, the entries with the running balance, balance at the end.</summary>
public sealed record KarigarMetalLedgerDto(Guid MetalId, string? MetalCode, decimal Opening, IReadOnlyList<KarigarEntryDto> Entries, decimal Closing);

public sealed record KarigarEntriesDto(
    Guid PartyId, string? PartyCode, string? PartyName, DateOnly From, DateOnly To, IReadOnlyList<KarigarMetalLedgerDto> Metals, OperationalReportMeta Meta);

public sealed class GetKarigarEntriesValidator : AbstractValidator<GetKarigarEntries>
{
    public GetKarigarEntriesValidator() => OperationalRules.Range(this, q => q.From, q => q.To);
}

public static class GetKarigarEntriesHandler
{
    public static async Task<KarigarEntriesDto> Handle(GetKarigarEntries query, OperationalReportGate gate, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var (from, to) = (query.From!.Value, query.To!.Value);
        var entries = await gate.Reader.KarigarEntriesAsync(report.CompanyId, report.Scope, null, to, query.PartyId, GetStockSummaryHandler.Ids(query.MetalIds), cancellationToken);
        var party = (await gate.Reader.PartiesAsync(report.CompanyId, [query.PartyId], cancellationToken)).TryGetValue(query.PartyId, out var p) ? p : default((string, string)?);
        if (party is null && entries.Count == 0)
        {
            throw new NotFoundException("Karigar", query.PartyId.ToString());
        }

        gate.EnsureWithinCap(entries.Count);
        var codes = await gate.UnitCodesAsync(entries.Select(e => e.UnitId), cancellationToken);
        var metals = (await gate.Reader.InventoryReferenceAsync(report.CompanyId, cancellationToken)).Metals.ToDictionary(m => m.Id, m => m.Code);
        var ledgers = entries.GroupBy(e => e.MetalId).Select(g => Ledger(g.Key, metals.GetValueOrDefault(g.Key), g.ToList(), from, codes))
            .OrderBy(l => l.MetalCode, StringComparer.Ordinal).ToList();
        return new KarigarEntriesDto(query.PartyId, party?.Item1, party?.Item2, from, to, ledgers, await gate.MetaAsync(report, cancellationToken));
    }

    private static KarigarMetalLedgerDto Ledger(Guid metalId, string? code, IReadOnlyList<KarigarEntryRow> entries, DateOnly from, IReadOnlyDictionary<Guid, string> codes)
    {
        var opening = entries.Where(e => e.EntryDate < from).Sum(e => e.DebitWeight - e.CreditWeight);
        var balance = opening;
        var rows = new List<KarigarEntryDto>();
        foreach (var e in entries.Where(e => e.EntryDate >= from).OrderBy(e => e.EntryDate).ThenBy(e => e.CreatedAt).ThenBy(e => e.EntryId))
        {
            balance += e.DebitWeight - e.CreditWeight;
            rows.Add(new KarigarEntryDto(e.EntryId, e.EntryDate, e.DocumentType, e.DocumentId, e.DocumentNumber, e.UnitId, codes.GetValueOrDefault(e.UnitId), e.DebitWeight,
                e.CreditWeight, balance, e.OwedValueChange));
        }

        return new KarigarMetalLedgerDto(metalId, code, opening, rows, balance);
    }
}

// ---- Board-rate history -----------------------------------------------------------------------------------------------

public sealed record GetBoardRateHistory(DateOnly? From, DateOnly? To, Guid? MetalId, IReadOnlyList<Guid>? PurityIds);

/// <summary>The rate in force at the end of a day; <see cref="Carried"/> when no rate was entered that day.</summary>
public sealed record BoardRateDayDto(DateOnly Date, decimal? Rate, bool Carried);

public sealed record BoardRateSeriesDto(
    Guid PurityId, string PurityCode, bool IsBasis, IReadOnlyList<BoardRateDayDto> Days, decimal? Min, decimal? Max, decimal? First, decimal? Last);

public sealed record BoardRateChangeDto(
    Guid RateId, Guid PurityId, string PurityCode, DateOnly RateDate, DateTimeOffset EffectiveAt, decimal RatePerGram, string Source, string? ApprovedBy);

public sealed record BoardRateHistoryDto(
    DateOnly From, DateOnly To, Guid MetalId, string MetalCode, IReadOnlyList<BoardRateSeriesDto> Series, IReadOnlyList<BoardRateChangeDto> Changes, OperationalReportMeta Meta);

public sealed class GetBoardRateHistoryValidator : AbstractValidator<GetBoardRateHistory>
{
    public GetBoardRateHistoryValidator()
    {
        OperationalRules.Range(this, q => q.From, q => q.To);
        RuleFor(q => q.MetalId).NotNull().WithErrorCode(OperationalReportErrors.ParameterInvalid).WithMessage("Choose the metal.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.To.Value.DayNumber - q.From.Value.DayNumber < StockReportLimits.MaxHistoryDays).WithName("to")
            .WithErrorCode(OperationalReportErrors.ParameterInvalid).WithMessage($"The range must not be longer than {StockReportLimits.MaxHistoryDays} days.");
    }
}

public static class GetBoardRateHistoryHandler
{
    /// <remarks>The approver is held as a user id; the answer carries the user's name (user ids are never shown).</remarks>
    public static async Task<BoardRateHistoryDto> Handle(GetBoardRateHistory query, OperationalReportGate gate, IUserNameResolver users, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(null, cancellationToken);
        var metalId = query.MetalId!.Value;
        var reference = await gate.Reader.InventoryReferenceAsync(report.CompanyId, cancellationToken);
        var metal = reference.Metals.FirstOrDefault(m => m.Id == metalId) ?? throw new NotFoundException("Metal", metalId.ToString());
        var rates = await gate.Reader.BoardRatesAsync(report.CompanyId, metalId, query.To!.Value, cancellationToken);
        var series = BoardRateDays.Series(reference.Purities.Where(p => p.MetalId == metalId).ToList(), rates, query.From!.Value, query.To.Value, query.PurityIds);
        var shown = rates.Where(r => r.RateDate >= query.From.Value && series.Any(s => s.PurityId == r.PurityId)).ToList();
        var names = await users.ResolveAsync(report.CompanyId, shown.Select(r => r.ApprovedBy), cancellationToken);
        var changes = shown.Select(r => new BoardRateChangeDto(r.RateId, r.PurityId, r.PurityCode, r.RateDate, r.EffectiveAt, r.RatePerGram, r.Source,
            r.ApprovedBy is { } by ? names.GetValueOrDefault(by) : null)).ToList();
        return new BoardRateHistoryDto(query.From.Value, query.To.Value, metalId, metal.Code, series, changes, await gate.MetaAsync(report, cancellationToken));
    }
}

/// <summary>End-of-day rates per purity (shared with the dashboard's <c>boardRates</c> widget).</summary>
public static class BoardRateDays
{
    /// <summary>
    /// The purities asked for (default: every purity of the metal, the basis first, then by sort order; purities known only from rates last),
    /// each with its end-of-day rate for every day of the range and the lowest / highest / first / last rate changed in the range.
    /// </summary>
    public static IReadOnlyList<BoardRateSeriesDto> Series(
        IReadOnlyList<InventoryPurityDto> purities, IReadOnlyList<BoardRateRow> rates, DateOnly from, DateOnly to, IReadOnlyList<Guid>? purityIds)
    {
        ArgumentNullException.ThrowIfNull(purities);
        ArgumentNullException.ThrowIfNull(rates);
        var known = purities.OrderByDescending(p => p.IsBasis).ThenBy(p => p.SortOrder).ThenBy(p => p.Code, StringComparer.Ordinal)
            .Select(p => (p.Id, p.Code, p.IsBasis)).ToList();
        known.AddRange(rates.Where(r => known.All(k => k.Id != r.PurityId)).GroupBy(r => r.PurityId).Select(g => (g.Key, g.Last().PurityCode, false)));
        var chosen = purityIds is { Count: > 0 } ? known.Where(k => purityIds.Contains(k.Id)).ToList() : known;
        return [.. chosen.Select(k => Of(k.Id, k.Code, k.IsBasis, rates.Where(r => r.PurityId == k.Id).ToList(), from, to))];
    }

    private static BoardRateSeriesDto Of(Guid purityId, string code, bool isBasis, IReadOnlyList<BoardRateRow> rates, DateOnly from, DateOnly to)
    {
        var days = new List<BoardRateDayDto>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            days.Add(EndOfDay(rates, day));
        }

        // Min / max / first / last over the rate changes of the range (several a day count); without a change in the range, over the days (carried rate).
        var changes = rates.Where(r => r.RateDate >= from && r.RateDate <= to).OrderBy(r => r.RateDate).ThenBy(r => r.EffectiveAt).Select(r => r.RatePerGram).ToList();
        var values = changes.Count > 0 ? changes : days.Where(d => d.Rate is not null).Select(d => d.Rate!.Value).ToList();
        return new BoardRateSeriesDto(purityId, code, isBasis, days, values.Count == 0 ? null : values.Min(), values.Count == 0 ? null : values.Max(),
            values.Count == 0 ? null : values[0], values.Count == 0 ? null : values[^1]);
    }

    /// <summary>The last effective rate of the day, else the rate carried from the latest earlier day (rates ordered by date and effective time).</summary>
    public static BoardRateDayDto EndOfDay(IReadOnlyList<BoardRateRow> rates, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var last = rates.Where(r => r.RateDate <= day).OrderBy(r => r.RateDate).ThenBy(r => r.EffectiveAt).LastOrDefault();
        return new BoardRateDayDto(day, last?.RatePerGram, last is not null && last.RateDate < day);
    }
}
