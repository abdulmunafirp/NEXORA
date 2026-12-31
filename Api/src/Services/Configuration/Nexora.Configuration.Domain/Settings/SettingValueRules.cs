using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nexora.Configuration.Domain.Settings;

/// <summary>
/// Validates a JSON value against a data type and its rules (ConfigurationSettings.md §1.1–§1.2). Rules (all optional):
/// <c>min</c>/<c>max</c> (Integer, Decimal), <c>minLength</c>/<c>maxLength</c>/<c>regex</c>/<c>format</c> (String;
/// <c>format: "iana-time-zone"</c>), <c>values</c> (Enum), <c>schema</c> (Json: <c>type</c> object|array and
/// <c>required</c> property names). Returns the failed rule, or null when the value is valid.
/// </summary>
public static partial class SettingValueRules
{
    public const string IanaTimeZoneFormat = "iana-time-zone";

    public static string? Validate(string dataType, JsonElement? rules, JsonElement value) => dataType switch
    {
        SettingDataTypes.String => ValidateString(rules, value),
        SettingDataTypes.Integer => ValidateNumber(rules, value, integer: true),
        SettingDataTypes.Decimal => ValidateNumber(rules, value, integer: false),
        SettingDataTypes.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : "a boolean (true/false) is required",
        SettingDataTypes.Enum => ValidateEnum(rules, value),
        SettingDataTypes.NumberingFormat => ValidateNumbering(rules, value),
        SettingDataTypes.Json => ValidateJson(rules, value),
        _ => $"unknown data type '{dataType}'",
    };

    /// <summary>
    /// The numbering grammar, plus the optional rule <c>requiredTokens</c> (e.g. <c>["TYPE"]</c> for a format shared by
    /// several journal types, Phase2B_Overview.md §4.1).
    /// </summary>
    private static string? ValidateNumbering(JsonElement? rules, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return "a numbering format string is required";
        }

        var format = value.GetString()!;
        if (NumberingFormat.Check(format) is { } problem)
        {
            return problem;
        }

        if (rules is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("requiredTokens", out var tokens) && tokens.ValueKind == JsonValueKind.Array)
        {
            foreach (var token in tokens.EnumerateArray().Select(t => t.GetString()).Where(t => !string.IsNullOrEmpty(t)))
            {
                if (!format.Contains($"{{{token}}}", StringComparison.Ordinal))
                {
                    return $"the format must contain {{{token}}}";
                }
            }
        }

        return null;
    }

    private static string? ValidateString(JsonElement? rules, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return "a text value is required";
        }

        var text = value.GetString()!;
        if (Number(rules, "minLength") is { } min && text.Length < min)
        {
            return $"at least {min} characters are required";
        }

        if (Number(rules, "maxLength") is { } max && text.Length > max)
        {
            return $"at most {max} characters are allowed";
        }

        if (Text(rules, "regex") is { } pattern && !Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
        {
            return $"the value must match {pattern}";
        }

        return Text(rules, "format") == IanaTimeZoneFormat && !IsIanaTimeZone(text) ? $"'{text}' is not an IANA time zone (e.g. Asia/Dubai)" : null;
    }

    private static string? ValidateNumber(JsonElement? rules, JsonElement value, bool integer)
    {
        if (value.ValueKind != JsonValueKind.Number || (integer && !value.TryGetInt64(out _)))
        {
            return integer ? "a whole number is required" : "a number is required";
        }

        var number = value.GetDecimal();
        if (Number(rules, "min") is { } min && number < min)
        {
            return $"the value must be at least {min.ToString(CultureInfo.InvariantCulture)}";
        }

        return Number(rules, "max") is { } max && number > max ? $"the value must be at most {max.ToString(CultureInfo.InvariantCulture)}" : null;
    }

    private static string? ValidateEnum(JsonElement? rules, JsonElement value)
    {
        var allowed = rules is { } r && r.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Select(v => v.GetString()).ToList()
            : [];
        if (allowed.Count == 0)
        {
            return "the definition lists no allowed values";
        }

        return value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString())
            ? null
            : $"the value must be one of: {string.Join(", ", allowed)}";
    }

    private static string? ValidateJson(JsonElement? rules, JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            return "a JSON object or array is required";
        }

        if (rules is not { } r || !r.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var type = schema.TryGetProperty("type", out var t) ? t.GetString() : null;
        if ((type == "object" && value.ValueKind != JsonValueKind.Object) || (type == "array" && value.ValueKind != JsonValueKind.Array))
        {
            return $"a JSON {type} is required";
        }

        var missing = schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array && value.ValueKind == JsonValueKind.Object
            ? required.EnumerateArray().Select(p => p.GetString()).FirstOrDefault(p => p is not null && !value.TryGetProperty(p, out _))
            : null;
        return missing is null ? null : $"the property '{missing}' is required";
    }

    private static bool IsIanaTimeZone(string id) =>
        id.Contains('/', StringComparison.Ordinal) || id == "UTC"
            ? TimeZoneInfo.TryFindSystemTimeZoneById(id, out _) && (id == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _))
            : false;

    private static decimal? Number(JsonElement? rules, string name) =>
        rules is { } r && r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;

    private static string? Text(JsonElement? rules, string name) =>
        rules is { } r && r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>
/// Numbering formats (ConfigurationSettings.md §1.1): tokens <c>{TYPE}</c>, <c>{FY}</c>, <c>{FY:yy-yy}</c> (financial year as <c>26-27</c>, Phase 4), <c>{YYYY}</c>, <c>{MM}</c>,
/// <c>{BRANCH}</c>, exactly one <c>{SEQ:n}</c> with n 3–10; literals only letters, digits, <c>-</c>, <c>/</c>,
/// <c>_</c>. Only the format is stored; gapless sequences are the Accounting Engine's job (Phase 2, D11).
/// </summary>
public static partial class NumberingFormat
{
    public const int MaxLength = 100;
    private static readonly string[] Tokens = ["TYPE", "FY", "FY:yy-yy", "YYYY", "MM", "BRANCH"];

    /// <summary>The first broken rule, or null when the format is valid.</summary>
    public static string? Check(string format)
    {
        if (string.IsNullOrWhiteSpace(format) || format.Length > MaxLength)
        {
            return $"the format must have 1-{MaxLength} characters";
        }

        var sequences = 0;
        foreach (var part in Split(format))
        {
            if (part.Token is null)
            {
                if (!LiteralPattern().IsMatch(part.Text))
                {
                    return $"'{part.Text}' contains characters other than letters, digits, '-', '/' and '_'";
                }
            }
            else if (SequencePattern().Match(part.Token) is { Success: true } seq)
            {
                var digits = int.Parse(seq.Groups[1].Value, CultureInfo.InvariantCulture);
                if (digits is < 3 or > 10)
                {
                    return "{SEQ:n} needs n between 3 and 10";
                }

                sequences++;
            }
            else if (!Tokens.Contains(part.Token))
            {
                return $"unknown token {{{part.Token}}}";
            }
        }

        return sequences == 1 ? null : "exactly one {SEQ:n} token is required";
    }

    /// <summary>An example number for a valid format (e.g. <c>JV-2026-000001</c>).</summary>
    public static string Preview(string format, string type = "JV", int year = 2026, int month = 1, string branch = "HQ", long sequence = 1)
    {
        var result = new StringBuilder();
        foreach (var part in Split(format))
        {
            result.Append(part.Token switch
            {
                null => part.Text,
                "TYPE" => type,
                "FY" or "YYYY" => year.ToString(CultureInfo.InvariantCulture),
                "FY:yy-yy" => $"{year % 100:00}-{(year + 1) % 100:00}",
                "MM" => month.ToString("00", CultureInfo.InvariantCulture),
                "BRANCH" => branch,
                _ => sequence.ToString(CultureInfo.InvariantCulture).PadLeft(int.Parse(SequencePattern().Match(part.Token).Groups[1].Value, CultureInfo.InvariantCulture), '0'),
            });
        }

        return result.ToString();
    }

    private static IEnumerable<(string Text, string? Token)> Split(string format)
    {
        var position = 0;
        while (position < format.Length)
        {
            var open = format.IndexOf('{', position);
            if (open < 0)
            {
                yield return (format[position..], null);
                yield break;
            }

            if (open > position)
            {
                yield return (format[position..open], null);
            }

            var close = format.IndexOf('}', open);
            if (close < 0)
            {
                yield return (format[open..], null); // an unclosed brace fails the literal rule
                yield break;
            }

            yield return (format[open..(close + 1)], format[(open + 1)..close]);
            position = close + 1;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9/_-]+$")]
    private static partial Regex LiteralPattern();

    [GeneratedRegex("^SEQ:([0-9]{1,2})$")]
    private static partial Regex SequencePattern();
}
