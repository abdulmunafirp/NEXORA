using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.BuildingBlocks.Application.Auditing;

/// <summary>
/// Audit record of a list export (BaseWorkflow §5.3 "Export"): who exported which list, with which filters and how many
/// rows. The rows themselves are never written to the audit trail.
/// </summary>
public static class ListExportAudit
{
    /// <summary>Builds the entry; <paramref name="filters"/> are the list criteria as sent by the client.</summary>
    public static AuditEntry Entry<T>(
        string category,
        string action,
        string entityType,
        ExportResult<T> result,
        IReadOnlyDictionary<string, object?> filters)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(filters);
        var metadata = new Dictionary<string, object?>(filters)
        {
            ["rowCount"] = result.Rows.Count,
            ["totalCount"] = result.TotalCount,
            ["truncated"] = result.Truncated,
            ["maxRows"] = result.MaxRows,
        };
        var cutOff = result.Truncated ? $", cut off at {result.MaxRows}" : string.Empty;
        return new AuditEntry
        {
            Category = category,
            Action = action,
            Summary = $"{entityType} list exported ({result.Rows.Count} of {result.TotalCount} rows{cutOff}).",
            EntityType = entityType,
            Metadata = metadata,
        };
    }
}
