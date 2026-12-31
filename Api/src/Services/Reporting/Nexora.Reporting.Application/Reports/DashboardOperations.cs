namespace Nexora.Reporting.Application.Reports;

// Phase 4 C12b: the management dashboard's "Operations" widgets (OperationalReports.md §3). Each widget equals the report it summarises
// and needs that report's view key; a widget the caller may not see is null and named in hiddenWidgets; while the company's operational
// data is not loaded the visible ones are null and operationalDataPending is set. Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>Sales of the range: invoices − returns (sales register totals), with the total per chart point.</summary>
public sealed record SalesWidgetDto(
    decimal Total, decimal Taxable, decimal NetWeight, decimal FineWeight, long Invoices, long Returns, IReadOnlyList<SalesPointDto> Points);

public sealed record SalesPointDto(string Label, DateOnly From, DateOnly To, decimal Total);

/// <summary>The end-of-day rate at <c>to</c> of a purity of the basis metal and its change against the previous day.</summary>
public sealed record BoardRateTileDto(Guid PurityId, string PurityCode, bool IsBasis, decimal? Rate, decimal? Previous, decimal? Change);

public sealed record BoardRatesWidgetDto(Guid MetalId, string MetalCode, DateOnly AsOf, IReadOnlyList<BoardRateTileDto> Rates);

public sealed record OverdueOrderDto(Guid OrderId, string Number, string PartyName, DateOnly PromisedDate, int DaysOverdue);

/// <summary>Overdue open orders as of today (order book with <c>overdueOnly</c>): count, Σ advance held, the five most overdue.</summary>
public sealed record OverdueOrdersWidgetDto(long Count, decimal AdvanceHeld, IReadOnlyList<OverdueOrderDto> Top);

/// <summary>Stock as of <c>to</c> per purity (stock summary grouped by purity); value null without the cost permission.</summary>
public sealed record StockByKaratDto(Guid? PurityId, string? PurityCode, long Pieces, decimal NetWeight, decimal FineWeight, decimal? Value);

/// <summary>Karigar metal totals of one metal as of <c>to</c>: Σ Dr fine balance, Σ owed fine, oldest open issue age (days).</summary>
public sealed record MetalWithKarigarsDto(Guid MetalId, string? MetalCode, decimal DrFineBalance, decimal OwedFine, int? OldestOpenDays);

public static class DashboardOperations
{
    public const int TopOverdue = 5;

    public sealed record Widgets(
        SalesWidgetDto? Sales, BoardRatesWidgetDto? BoardRates, OverdueOrdersWidgetDto? OverdueOrders, IReadOnlyList<StockByKaratDto>? StockByKarat,
        IReadOnlyList<MetalWithKarigarsDto>? MetalWithKarigars, bool Pending);

    /// <summary>Adds the hidden widget names and computes the visible ones (none while the operational data is not loaded).</summary>
    public static async Task<Widgets> BuildAsync(
        DashboardWorkspace ws, ReportContext report, GetDashboard query, IReadOnlyList<DashboardPoint> points, DateOnly from, DateOnly to, List<string> hidden,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ws);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(hidden);
        Hide(hidden, query.Sales, DashboardWidgets.Sales, DashboardWidgets.OverdueOrders);
        Hide(hidden, query.Stock, DashboardWidgets.BoardRates, DashboardWidgets.StockByKarat);
        Hide(hidden, query.Purchases, DashboardWidgets.MetalWithKarigars);
        if (!(query.Sales || query.Stock || query.Purchases))
        {
            return new Widgets(null, null, null, null, null, false);
        }

        if (!report.Company.IsOperationalReady)
        {
            return new Widgets(null, null, null, null, null, true);
        }

        return new Widgets(
            query.Sales ? await SalesAsync(ws, report, points, from, to, cancellationToken) : null,
            query.Stock ? await BoardRatesAsync(ws, report, to, cancellationToken) : null,
            query.Sales ? await OverdueAsync(ws, report, cancellationToken) : null,
            query.Stock ? await StockByKaratAsync(ws, report, to, query.CostView, cancellationToken) : null,
            query.Purchases ? await KarigarsAsync(ws, report, to, cancellationToken) : null,
            false);
    }

    private static void Hide(List<string> hidden, bool visible, params string[] widgets)
    {
        if (!visible)
        {
            hidden.AddRange(widgets);
        }
    }

    private static async Task<SalesWidgetDto> SalesAsync(
        DashboardWorkspace ws, ReportContext report, IReadOnlyList<DashboardPoint> points, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var days = await ws.Operational.SalesByDayAsync(report.CompanyId, report.Scope, from, to, cancellationToken);
        var series = points.Select(p => new SalesPointDto(p.Label, p.From, p.To, days.Where(d => d.Date >= p.From && d.Date <= p.To).Sum(d => d.Total))).ToList();
        return new SalesWidgetDto(days.Sum(d => d.Total), days.Sum(d => d.Taxable), days.Sum(d => d.NetWeight), days.Sum(d => d.FineWeight), days.Sum(d => d.Invoices),
            days.Sum(d => d.Returns), series);
    }

    /// <summary>
    /// The basis metal is the first metal (by code) with an active rate-basis purity and a rate on or before <c>to</c>; its purities come
    /// basis first, then by sort order, as the board-rate history lists them.
    /// </summary>
    private static async Task<BoardRatesWidgetDto?> BoardRatesAsync(DashboardWorkspace ws, ReportContext report, DateOnly to, CancellationToken cancellationToken)
    {
        var reference = await ws.Operational.InventoryReferenceAsync(report.CompanyId, cancellationToken);
        foreach (var metal in reference.Metals.Where(m => m.Active && reference.Purities.Any(p => p.MetalId == m.Id && p.IsBasis && p.Active)))
        {
            var rates = await ws.Operational.BoardRatesAsync(report.CompanyId, metal.Id, to, cancellationToken);
            if (rates.Count == 0)
            {
                continue;
            }

            var series = BoardRateDays.Series([.. reference.Purities.Where(p => p.MetalId == metal.Id && p.Active)], rates, to.AddDays(-1), to, null);
            var tiles = series.Select(s => new BoardRateTileDto(s.PurityId, s.PurityCode, s.IsBasis, s.Days[^1].Rate, s.Days[0].Rate,
                s.Days[^1].Rate is { } now && s.Days[0].Rate is { } before ? now - before : null)).ToList();
            return new BoardRatesWidgetDto(metal.Id, metal.Code, to, tiles);
        }

        return null;
    }

    private static async Task<OverdueOrdersWidgetDto> OverdueAsync(DashboardWorkspace ws, ReportContext report, CancellationToken cancellationToken)
    {
        var today = ws.UtcToday;
        var filter = new OrderBookFilter(today, OrderBookStatuses.Open, null, null, true);
        var (totals, rows) = await ws.Operational.OrdersAsync(report.CompanyId, report.Scope, filter, 0, TopOverdue, cancellationToken);
        return new OverdueOrdersWidgetDto(totals.Orders, totals.AdvanceHeld,
            [.. rows.Select(r => new OverdueOrderDto(r.OrderId, r.Number, r.PartyName, r.PromisedDate, today.DayNumber - r.PromisedDate.DayNumber))]);
    }

    private static async Task<IReadOnlyList<StockByKaratDto>> StockByKaratAsync(
        DashboardWorkspace ws, ReportContext report, DateOnly to, bool costView, CancellationToken cancellationToken)
    {
        var filter = new StockSummaryFilter(to, null, null, null, [StockSummaryGroups.Purity], false);
        var rows = await ws.Operational.StockSummaryAsync(report.CompanyId, report.Scope, filter, cancellationToken);
        return [.. rows.OrderBy(r => r.PurityCode, StringComparer.Ordinal)
            .Select(r => new StockByKaratDto(r.PurityId, r.PurityCode, r.Pieces, r.NetWeight, r.FineWeight, costView ? r.Value : null))];
    }

    private static async Task<IReadOnlyList<MetalWithKarigarsDto>> KarigarsAsync(DashboardWorkspace ws, ReportContext report, DateOnly to, CancellationToken cancellationToken)
    {
        var limits = (await ws.Ageing.GetAsync(report.CompanyId, cancellationToken)).Buckets;
        var entries = await ws.Operational.KarigarEntriesAsync(report.CompanyId, report.Scope, null, to, null, null, cancellationToken);
        var balances = await KarigarBalances.BuildAsync(ws.Operational, report.CompanyId, entries, to, limits, false, cancellationToken);
        return [.. balances.Totals.Select(t => new MetalWithKarigarsDto(t.MetalId, t.MetalCode, t.DrBalance, t.OwedFine, t.OldestOpenDays))];
    }
}
