using System.Globalization;
using System.Text.RegularExpressions;

namespace Nexora.BuildingBlocks.Application.Numbering;

/// <summary>
/// Rendering of master-data code formats (party codes, design codes – Phase4_C3_Task_Plan.md E-C3-10): <c>{SEQ:n}</c> (the
/// sequence padded to n digits), <c>{YYYY}</c> and <c>{FY}</c> (calendar year), <c>{MM}</c>; <c>{TYPE}</c> and <c>{BRANCH}</c>
/// render empty; unknown tokens stay as typed. Master codes use a row-locked sequence (gaps harmless); gapless document
/// numbers keep their own formatter.
/// </summary>
public static partial class CodeFormat
{
    /// <summary>Renders <paramref name="format"/> for one sequence value.</summary>
    /// <param name="format">The code format.</param>
    /// <param name="sequence">The sequence value of <c>{SEQ:n}</c>.</param>
    /// <param name="at">Time of the year / month tokens (now when not given).</param>
    /// <param name="branchCode">Value of <c>{BRANCH}</c> (tag and lot numbers, Phase4_C4_Task_Plan.md W7); empty when not given.</param>
    public static string Render(string format, long sequence, DateTimeOffset? at = null, string? branchCode = null)
    {
        ArgumentNullException.ThrowIfNull(format);
        var now = at ?? DateTimeOffset.UtcNow;
        return TokenPattern().Replace(format, m => m.Groups[1].Value switch
        {
            "YYYY" or "FY" => now.Year.ToString(CultureInfo.InvariantCulture),
            "MM" => now.Month.ToString("00", CultureInfo.InvariantCulture),
            "BRANCH" => branchCode ?? string.Empty,
            "TYPE" => string.Empty,
            var token when token.StartsWith("SEQ:", StringComparison.Ordinal) && int.TryParse(token[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var digits)
                => sequence.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0'),
            _ => m.Value,
        });
    }

    [GeneratedRegex(@"\{([A-Z]+(?::[0-9]+)?)\}")]
    private static partial Regex TokenPattern();
}
