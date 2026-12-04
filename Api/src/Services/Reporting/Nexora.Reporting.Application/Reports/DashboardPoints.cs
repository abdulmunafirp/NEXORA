using System.Globalization;

namespace Nexora.Reporting.Application.Reports;

/// <summary>Technical limits of the management dashboard (section <c>Reporting:Dashboard</c>, ManagementDashboard.md §1.3, §4).</summary>
public sealed class DashboardOptions
{
    public const string SectionName = "Reporting:Dashboard";

    /// <summary>Most chart points of one answer; a longer range answers 400 <c>dashboard.range_too_long</c>.</summary>
    public int MaxPoints { get; set; } = 36;

    /// <summary>Ranges up to this many days get one point per day.</summary>
    public int DailyMaxDays { get; set; } = 31;

    /// <summary>Ranges up to this many days (and above <see cref="DailyMaxDays"/>) get one point per week (Monday–Sunday).</summary>
    public int WeeklyMaxDays { get; set; } = 92;

    /// <summary>Parties listed per ledger (largest balances).</summary>
    public int TopParties { get; set; } = 5;

    /// <summary>Recent postings listed (last rows of the journal register in the range).</summary>
    public int RecentPostings { get; set; } = 10;

    public bool IsValid() =>
        MaxPoints is >= 1 and <= 366 && DailyMaxDays is >= 1 and <= 366 && WeeklyMaxDays >= DailyMaxDays && WeeklyMaxDays <= 3660
        && TopParties is >= 1 and <= 50 && RecentPostings is >= 1 and <= 100;
}

/// <summary>Granularity of the dashboard chart points.</summary>
public static class DashboardGranularity
{
    public const string Day = "Day";
    public const string Week = "Week";
    public const string Period = "Period";
}

/// <summary>
/// One chart point: its dates (cut at the range ends) and, when it covers exactly one accounting period, that period
/// (<see cref="WholePeriodId"/>) – those points read <c>period_balances</c> like the statements, the others read
/// <c>ledger_lines</c> by posting date like the General Ledger.
/// </summary>
public sealed record DashboardPoint(string Label, DateOnly From, DateOnly To, Guid? WholePeriodId);

/// <summary>Builds the chart points of a range (ManagementDashboard.md §1.3).</summary>
public static class DashboardPoints
{
    public const string RangeTooLong = "dashboard.range_too_long";

    public static string GranularityOf(DateOnly from, DateOnly to, DashboardOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var days = to.DayNumber - from.DayNumber + 1;
        return days <= options.DailyMaxDays ? DashboardGranularity.Day : days <= options.WeeklyMaxDays ? DashboardGranularity.Week : DashboardGranularity.Period;
    }

    /// <exception cref="FluentValidation.ValidationException">More points than <see cref="DashboardOptions.MaxPoints"/>.</exception>
    public static IReadOnlyList<DashboardPoint> Build(DateOnly from, DateOnly to, string granularity, IReadOnlyList<ReportPeriod> periods, DashboardOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var points = granularity switch
        {
            DashboardGranularity.Day => Days(from, to),
            DashboardGranularity.Week => Weeks(from, to),
            _ => Periods(from, to, periods),
        };
        if (points.Count > options.MaxPoints)
        {
            throw ReportErrors.Invalid("to", RangeTooLong,
                string.Create(CultureInfo.InvariantCulture, $"The range has {points.Count} chart points; choose a range of at most {options.MaxPoints} accounting periods."));
        }

        return points;
    }

    private static List<DashboardPoint> Days(DateOnly from, DateOnly to)
    {
        var points = new List<DashboardPoint>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            points.Add(new DashboardPoint(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), day, day, null));
        }

        return points;
    }

    /// <summary>Monday–Sunday weeks (ISO 8601), the first and last cut at the range ends.</summary>
    private static List<DashboardPoint> Weeks(DateOnly from, DateOnly to)
    {
        var points = new List<DashboardPoint>();
        var start = from;
        while (start <= to)
        {
            var monday = start.AddDays(-(((int)start.DayOfWeek + 6) % 7));
            var end = monday.AddDays(6) < to ? monday.AddDays(6) : to;
            points.Add(new DashboardPoint(monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start, end, null));
            start = end.AddDays(1);
        }

        return points;
    }

    /// <summary>
    /// One point per accounting period overlapping the range (cut at the ends); stretches outside every period get one point
    /// per calendar month (by posting date, as the General Ledger counts them).
    /// </summary>
    private static List<DashboardPoint> Periods(DateOnly from, DateOnly to, IReadOnlyList<ReportPeriod> periods)
    {
        var points = new List<DashboardPoint>();
        var cursor = from;
        foreach (var period in periods.Where(p => p.EndDate >= from && p.StartDate <= to).OrderBy(p => p.StartDate))
        {
            if (period.StartDate > cursor)
            {
                points.AddRange(Months(cursor, period.StartDate.AddDays(-1)));
            }

            var start = period.StartDate > from ? period.StartDate : from;
            var end = period.EndDate < to ? period.EndDate : to;
            var whole = start == period.StartDate && end == period.EndDate;
            points.Add(new DashboardPoint(period.Name, start, end, whole ? period.Id : null));
            cursor = end.AddDays(1);
        }

        if (cursor <= to)
        {
            points.AddRange(Months(cursor, to));
        }

        return points;
    }

    /// <summary>Calendar months of a stretch without accounting periods, cut at its ends.</summary>
    private static IEnumerable<DashboardPoint> Months(DateOnly from, DateOnly to)
    {
        var start = from;
        while (start <= to)
        {
            var monthEnd = new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
            var end = monthEnd < to ? monthEnd : to;
            yield return new DashboardPoint(start.ToString("MMM yyyy", CultureInfo.InvariantCulture), start, end, null);
            start = end.AddDays(1);
        }
    }
}
