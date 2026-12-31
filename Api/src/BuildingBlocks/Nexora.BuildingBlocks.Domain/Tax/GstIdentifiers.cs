using System.Text.RegularExpressions;

namespace Nexora.BuildingBlocks.Domain.Tax;

/// <summary>
/// Indian GST identification number (GSTIN) checks (PartyMaster.md §1.2, TaxConfiguration.md §1.2; Phase4_C1_Task_Plan.md K11):
/// 15 characters <c>SS PPPPPPPPPP E Z C</c> – two-digit state code, the holder's PAN, entity number, the letter Z and a
/// mod-36 check character. Shared by the Party service and Accounting Configuration (tax registrations, C2).
/// </summary>
public static partial class GstinValidator
{
    public const int Length = 15;
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>Upper-cased, trimmed value, or null when blank.</summary>
    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    /// <summary>Whether <paramref name="gstin"/> (already normalised) matches the GSTIN pattern.</summary>
    public static bool HasValidFormat(string? gstin) => gstin is not null && Pattern().IsMatch(gstin);

    /// <summary>Whether the pattern matches and the 15th character is the mod-36 check character of the first 14.</summary>
    public static bool IsValid(string? gstin) => HasValidFormat(gstin) && gstin![14] == CheckCharacter(gstin.AsSpan(0, 14));

    /// <summary>The state code (first two digits) of a GSTIN with a valid format.</summary>
    public static string StateCode(string gstin) => gstin[..2];

    /// <summary>The PAN embedded in a GSTIN (characters 3–12).</summary>
    public static string Pan(string gstin) => gstin.Substring(2, 10);

    /// <summary>The mod-36 check character of the first 14 characters (odd positions weight 1, even positions weight 2).</summary>
    public static char CheckCharacter(ReadOnlySpan<char> first14)
    {
        if (first14.Length != 14)
        {
            throw new ArgumentException("The check character is computed over exactly 14 characters.", nameof(first14));
        }

        var sum = 0;
        for (var i = 0; i < 14; i++)
        {
            var value = Alphabet.IndexOf(first14[i], StringComparison.Ordinal);
            if (value < 0)
            {
                throw new ArgumentException("Only digits and upper-case letters are allowed.", nameof(first14));
            }

            var product = value * (i % 2 == 0 ? 1 : 2);
            sum += (product / 36) + (product % 36);
        }

        return Alphabet[(36 - (sum % 36)) % 36];
    }

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

/// <summary>Indian permanent account number (PAN) format check: five letters, four digits, one letter.</summary>
public static partial class PanValidator
{
    public const int Length = 10;

    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public static bool IsValid(string? pan) => pan is not null && Pattern().IsMatch(pan);

    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
