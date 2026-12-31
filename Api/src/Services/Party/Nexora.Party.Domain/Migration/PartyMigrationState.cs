namespace Nexora.Party.Domain.Migration;

/// <summary>States of a company's party migration (PartyMaster.md §1.8, table <c>party_migrations</c>).</summary>
public static class PartyMigrationStates
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Migrated = "Migrated";
    public const string Failed = "Failed";
}

/// <summary>
/// Migration of one company's Phase 2B parties from the Accounting Engine (Phase4_C1_Task_Plan.md §2.3). A company becomes
/// <see cref="PartyMigrationStates.Migrated"/> only after the Engine accepted the checksum and switched its party master.
/// </summary>
public sealed class PartyMigrationRun
{
    private PartyMigrationRun()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string State { get; private set; } = PartyMigrationStates.Pending;

    public int SourceCount { get; private set; }

    public int ImportedCount { get; private set; }

    public bool ChecksumMatches { get; private set; }

    /// <summary>JSON: ids and field names only, never tax-id values.</summary>
    public string? Differences { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? StartedBy { get; private set; }

    public int Attempts { get; private set; }

    public static PartyMigrationRun Pending(Guid organizationId) => new() { OrganizationId = organizationId };

    /// <summary>A company created after C1: nothing to import, the Party service owns its parties from the start.</summary>
    public static PartyMigrationRun Born(Guid organizationId, DateTimeOffset at) =>
        new() { OrganizationId = organizationId, State = PartyMigrationStates.Migrated, ChecksumMatches = true, CompletedAt = at, StartedBy = "system:organization-created" };

    public bool IsMigrated => State == PartyMigrationStates.Migrated;

    public void Start(string startedBy, DateTimeOffset at)
    {
        State = PartyMigrationStates.Running;
        StartedBy = startedBy;
        StartedAt = at;
        CompletedAt = null;
        Differences = null;
        ChecksumMatches = false;
        Attempts++;
    }

    public void Imported(int sourceCount, int importedCount)
    {
        SourceCount = sourceCount;
        ImportedCount = importedCount;
    }

    public void Complete(DateTimeOffset at)
    {
        State = PartyMigrationStates.Migrated;
        ChecksumMatches = true;
        Differences = null;
        CompletedAt = at;
    }

    public void Fail(string differencesJson, DateTimeOffset at)
    {
        State = PartyMigrationStates.Failed;
        ChecksumMatches = false;
        Differences = differencesJson;
        CompletedAt = at;
    }

    /// <summary>
    /// Development-only (runtime tests): the Engine's engine-mode hook gave the company's party master back to the Engine,
    /// so this service no longer owns it until the migration runs again.
    /// </summary>
    public void ReopenForTests()
    {
        State = PartyMigrationStates.Pending;
        ChecksumMatches = false;
        Differences = null;
        CompletedAt = null;
    }
}
