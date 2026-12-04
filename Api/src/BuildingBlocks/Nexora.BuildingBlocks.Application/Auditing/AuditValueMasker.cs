using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nexora.BuildingBlocks.Application.Auditing;

/// <summary>
/// Turns audit value sets into the JSON text carried by <c>AuditRecordedV1</c> (AuditTrail.md §1.1 business rules):
/// <list type="bullet">
/// <item>defensively masks every property whose name contains <c>password</c>, <c>secret</c> or <c>token</c>
/// (case-insensitive, at any depth) as <c>"***"</c>;</item>
/// <item>limits each JSON value to 32 KB (UTF-8); a larger value is replaced by a valid JSON object with a
/// truncation marker and a shortened preview.</item>
/// </list>
/// </summary>
public static class AuditValueMasker
{
    /// <summary>Maximum size of one JSON field in bytes.</summary>
    public const int MaxJsonBytes = 32 * 1024;

    /// <summary>Replacement for masked values.</summary>
    public const string MaskedValue = "***";

    /// <summary>Maximum summary length (column <c>summary varchar(500)</c>).</summary>
    public const int MaxSummaryLength = 500;

    private static readonly string[] SensitiveNameParts = ["password", "secret", "token"];

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Serialises, masks and size-limits a value set. Returns <c>null</c> for <c>null</c> or empty input.</summary>
    public static string? ToJson(IReadOnlyDictionary<string, object?>? values)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var node = JsonSerializer.SerializeToNode(values, SerializerOptions);
        Mask(node);
        var json = node?.ToJsonString(SerializerOptions) ?? "{}";
        return Encoding.UTF8.GetByteCount(json) <= MaxJsonBytes ? json : Truncate(json);
    }

    /// <summary>
    /// Masks sensitive properties in JSON text that was produced elsewhere (defence in depth in the Audit consumer).
    /// Returns the input unchanged when it is not valid JSON; <c>null</c> stays <c>null</c>.
    /// </summary>
    public static string? MaskJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            var node = JsonNode.Parse(json);
            Mask(node);
            return node?.ToJsonString(SerializerOptions) ?? json;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>Whether a property name must never carry a value in an audit record.</summary>
    public static bool IsSensitiveName(string name) =>
        SensitiveNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>Limits a summary to <see cref="MaxSummaryLength"/> characters.</summary>
    public static string LimitSummary(string summary) =>
        summary.Length <= MaxSummaryLength ? summary : summary[..(MaxSummaryLength - 1)] + "…";

    private static void Mask(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var name in obj.Select(p => p.Key).ToList())
                {
                    if (IsSensitiveName(name))
                    {
                        obj[name] = MaskedValue;
                    }
                    else
                    {
                        Mask(obj[name]);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    Mask(item);
                }

                break;
        }
    }

    private static string Truncate(string json)
    {
        // Keep the marker object itself well below the limit (preview characters may be multi-byte).
        var previewLength = Math.Min(json.Length, (MaxJsonBytes / 4) - 256);
        var marker = new JsonObject
        {
            ["_truncated"] = true,
            ["_originalBytes"] = Encoding.UTF8.GetByteCount(json),
            ["_preview"] = json[..previewLength],
        };
        return marker.ToJsonString(SerializerOptions);
    }
}
