using System.Globalization;
using System.Text.RegularExpressions;

namespace Nexora.BuildingBlocks.Application.Numbering;

/// <summary>What a gapless document number is rendered from (Phase4_Overview.md §4.1, Phase4_C4_Task_Plan.md W6).</summary>
/// <param name="TypeToken">Value of <c>{TYPE}</c> (e.g. <c>JV</c>), empty when the document has none.</param>
/// <param name="YearCode">Financial year code (<c>{FY}</c>).</param>
/// <param name="YearStart">First day of the financial year (<c>{FY:yy-yy}</c>).</param>
/// <param name="YearEnd">Last day of the financial year (<c>{FY:yy-yy}</c>).</param>
/// <param name="Date">Document date (<c>{YYYY}</c>, <c>{MM}</c>).</param>
/// <param name="BranchCode">Branch code (<c>{BRANCH}</c>).</param>
/// <param name="Sequence">Sequence value (<c>{SEQ:n}</c>).</param>
public sealed record DocumentNumberContext(string TypeToken, string YearCode, DateOnly? YearStart, DateOnly? YearEnd, DateOnly Date, string BranchCode, long Sequence);

/// <summary>
/// Gapless document numbers from a NumberingFormat (ConfigurationSettings.md §1.1): <c>{TYPE}</c>, <c>{FY}</c> (year code),
/// <c>{FY:yy-yy}</c> (two-digit start and end years of the financial year, e.g. <c>26-27</c>), <c>{YYYY}</c> / <c>{MM}</c> (document
/// date), <c>{BRANCH}</c> (branch code), <c>{SEQ:n}</c> (sequence zero-padded to n digits). Unknown tokens stay as typed. Shared by
/// the Accounting Engine and the operational services; the sequence itself is the caller's (row-locked, inside the posting).
/// </summary>
public static partial class DocumentNumber
{
    public const string FinancialYearShortToken = "FY:yy-yy";

    public static string Format(string format, DocumentNumberContext context)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(context);
        return TokenPattern().Replace(format, m => m.Groups[1].Value switch
        {
            "TYPE" => context.TypeToken,
            "FY" => context.YearCode,
            FinancialYearShortToken => ShortYears(context),
            "YYYY" => context.Date.Year.ToString("0000", CultureInfo.InvariantCulture),
            "MM" => context.Date.Month.ToString("00", CultureInfo.InvariantCulture),
            "BRANCH" => context.BranchCode,
            var token when SequencePattern().Match(token) is { Success: true } seq =>
                context.Sequence.ToString(CultureInfo.InvariantCulture).PadLeft(int.Parse(seq.Groups[1].Value, CultureInfo.InvariantCulture), '0'),
            _ => m.Value,
        });
    }

    /// <summary>Whether the format numbers per branch (holds <c>{BRANCH}</c>).</summary>
    public static bool IsPerBranch(string format) => format.Contains("{BRANCH}", StringComparison.Ordinal);

    private static string ShortYears(DocumentNumberContext context)
    {
        var start = context.YearStart ?? context.Date;
        var end = context.YearEnd ?? start;
        return $"{start.Year % 100:00}-{end.Year % 100:00}";
    }

    [GeneratedRegex(@"\{([A-Z]+(?::(?:\d+|yy-yy))?)\}")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"^SEQ:(\d+)$")]
    private static partial Regex SequencePattern();
}
