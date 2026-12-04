using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Nexora.Audit.Domain.AuditRecords;

/// <summary>
/// Canonical JSON and SHA-256 hash chain of audit records (AuditTrail.md §1.2). The format is documented in
/// <c>docs/implementation/Phase1_Audit_Service.md</c> so an external tool can recompute the chain:
/// <list type="bullet">
/// <item>one JSON object, fields in the fixed order of <see cref="WriteCanonical"/>, no whitespace;</item>
/// <item>timestamps UTC, <c>yyyy-MM-ddTHH:mm:ss.ffffffZ</c> (microseconds);</item>
/// <item>JSON value fields embedded as JSON (not strings): object keys sorted ordinally, numbers in invariant
/// decimal form, strings escaped with the default JSON encoder;</item>
/// <item><c>record_hash</c> = lower-case hex SHA-256 of the UTF-8 bytes; the first record's <c>previous_hash</c> is 64 zeros.</item>
/// </list>
/// </summary>
public static class AuditHashChain
{
    /// <summary><c>previous_hash</c> of the first record in the chain.</summary>
    public static readonly string GenesisHash = new('0', AuditRecord.HashLength);

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.Default,
    };

    /// <summary>Truncates to whole microseconds and converts to UTC (PostgreSQL <c>timestamptz</c> precision).</summary>
    public static DateTimeOffset ToStoragePrecision(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    /// <summary>Hash of a record over its canonical JSON (which includes <c>previous_hash</c>).</summary>
    public static string ComputeHash(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson(record)));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>Canonical JSON of a record (hash input).</summary>
    public static string CanonicalJson(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteCanonical(writer, record);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// Canonical text of a JSON value field. Input that is not valid JSON, or not an object, is wrapped as
    /// <c>{"_value": ...}</c> so the stored column is always a JSON object.
    /// </summary>
    public static string CanonicalJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return CanonicalValue(document.RootElement);
            }

            return Wrap(writer => WriteCanonicalValue(writer, document.RootElement));
        }
        catch (JsonException)
        {
            return Wrap(writer => writer.WriteStringValue(json));
        }
    }

    private static string Wrap(Action<Utf8JsonWriter> writeValue)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("_value");
            writeValue(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string CanonicalValue(JsonElement element)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteCanonicalValue(writer, element);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, AuditRecord record)
    {
        writer.WriteStartObject();
        writer.WriteString("id", record.Id.ToString("D"));
        writer.WriteNumber("sequenceNumber", record.SequenceNumber);
        writer.WriteString("occurredAt", FormatTimestamp(record.OccurredAt));
        writer.WriteString("recordedAt", FormatTimestamp(record.RecordedAt));
        writer.WriteString("sourceService", record.SourceService);
        writer.WriteString("category", record.Category);
        writer.WriteString("action", record.Action);
        writer.WriteString("outcome", record.Outcome);
        WriteNullableString(writer, "userId", record.UserId);
        WriteNullableString(writer, "organizationId", record.OrganizationId?.ToString("D"));
        WriteNullableString(writer, "entityType", record.EntityType);
        WriteNullableString(writer, "entityId", record.EntityId);
        writer.WriteString("summary", record.Summary);
        WriteJsonField(writer, "previousValues", record.PreviousValues);
        WriteJsonField(writer, "newValues", record.NewValues);
        WriteNullableString(writer, "clientIp", record.ClientIp);
        WriteNullableString(writer, "userAgent", record.UserAgent);
        WriteNullableString(writer, "correlationId", record.CorrelationId);
        WriteJsonField(writer, "metadata", record.Metadata);
        writer.WriteString("previousHash", record.PreviousHash);
        writer.WriteEndObject();
    }

    private static string FormatTimestamp(DateTimeOffset value) =>
        ToStoragePrecision(value).UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteJsonField(Utf8JsonWriter writer, string name, string? json)
    {
        writer.WritePropertyName(name);
        if (json is null)
        {
            writer.WriteNullValue();
            return;
        }

        using var document = JsonDocument.Parse(json);
        WriteCanonicalValue(writer, document.RootElement);
    }

    private static void WriteCanonicalValue(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalValue(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalValue(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                WriteCanonicalNumber(writer, element);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    /// <summary>Numbers in invariant decimal form (matches PostgreSQL <c>jsonb</c> numeric output, e.g. 1E2 → 100).</summary>
    private static void WriteCanonicalNumber(Utf8JsonWriter writer, JsonElement element)
    {
        var raw = element.GetRawText();
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            writer.WriteRawValue(value.ToString(CultureInfo.InvariantCulture), skipInputValidation: true);
        }
        else
        {
            writer.WriteRawValue(raw, skipInputValidation: true);
        }
    }
}
