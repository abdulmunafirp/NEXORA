using System.Text.Json;

namespace Nexora.Contracts.IntegrationEvents.Reporting;

/// <summary>
/// Phase 4 C12 (E-C12-1): the JSON form of the records served by gRPC <c>ReportingFeed.ListRecords</c> – camelCase web defaults of
/// System.Text.Json, used by the owners to write and by Reporting to read the same integration event records.
/// </summary>
public static class ReportingFeedJson
{
    /// <summary>Serializer options shared by writers and readers.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>The record as JSON.</summary>
    public static string Write<T>(T record) => JsonSerializer.Serialize(record, Options);

    /// <summary>The record read back from JSON.</summary>
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException($"Empty {typeof(T).Name} record.");
}
