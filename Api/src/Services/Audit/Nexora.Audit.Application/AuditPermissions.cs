using Nexora.Contracts.IntegrationEvents.Authorization;

namespace Nexora.Audit.Application;

/// <summary>Permission keys declared by the Audit service (AuditTrail.md §1.5).</summary>
public static class AuditPermissions
{
    public const string ViewRecords = "audit.record.view";
    public const string VerifyIntegrity = "audit.integrity.verify";
    public const string ExportRecords = "audit.record.export";

    public static IReadOnlyList<string> All { get; } = [ViewRecords, VerifyIntegrity, ExportRecords];

    /// <summary>The service's permission catalogue, registered with User Administration at startup.</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(ViewRecords, "Search and view audit records."),
        new(ExportRecords, "Export audit records to CSV or PDF."),
        new(VerifyIntegrity, "Verify the integrity of the audit hash chain."),
    ];
}
