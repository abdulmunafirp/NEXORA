namespace Nexora.BuildingBlocks.Application.Paging;

/// <summary>Export settings (configuration section <c>Export</c>).</summary>
public sealed class ExportOptions
{
    public const string SectionName = "Export";
    public const int MinMaxRows = 1;
    public const int UpperMaxRows = 100_000;

    /// <summary>Maximum rows one export returns; larger results are cut off and flagged as truncated.</summary>
    public int MaxRows { get; set; } = 10_000;
}

/// <summary>
/// Rows of an export (all rows matching the filters, up to <see cref="MaxRows"/>). <see cref="Truncated"/> tells the
/// client that <see cref="TotalCount"/> rows matched but only the first <see cref="MaxRows"/> were returned.
/// </summary>
/// <typeparam name="T">Row type.</typeparam>
public sealed record ExportResult<T>(IReadOnlyList<T> Rows, long TotalCount, bool Truncated, int MaxRows)
{
    /// <summary>From a search that was run with page 1 and page size <paramref name="maxRows"/>.</summary>
    public static ExportResult<T> FromPage(PagedResult<T> page, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new ExportResult<T>(page.Items, page.TotalCount, page.TotalCount > page.Items.Count, maxRows);
    }

    /// <summary>From a complete in-memory list, cut off at <paramref name="maxRows"/>.</summary>
    public static ExportResult<T> FromList(IReadOnlyList<T> rows, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Count <= maxRows
            ? new ExportResult<T>(rows, rows.Count, false, maxRows)
            : new ExportResult<T>(rows.Take(maxRows).ToList(), rows.Count, true, maxRows);
    }
}
