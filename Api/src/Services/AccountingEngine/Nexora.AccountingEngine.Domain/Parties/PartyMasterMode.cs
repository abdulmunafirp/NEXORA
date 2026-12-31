using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.Parties;

/// <summary>Who owns a company's party master (Phase4_Database_Design.md §4.2).</summary>
public static class PartyMasterModes
{
    /// <summary>Phase 2B: the Engine's own party endpoints write the parties.</summary>
    public const string Engine = "Engine";

    /// <summary>Phase 4: the Party service owns the master; the Engine keeps a projection fed by <c>PartySnapshotV1</c>.</summary>
    public const string PartyService = "PartyService";
}

/// <summary>
/// The party-master mode of one company (table <c>party_master_modes</c>). Once <see cref="PartyMasterModes.PartyService"/>
/// it never goes back (database guard), except through the Development-only engine-mode hook of the runtime tests.
/// </summary>
public sealed class PartyMasterMode
{
    private PartyMasterMode()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Mode { get; private set; } = PartyMasterModes.Engine;

    public DateTimeOffset? SwitchedAt { get; private set; }

    public bool IsPartyService => Mode == PartyMasterModes.PartyService;

    public static PartyMasterMode Switched(Guid organizationId, DateTimeOffset at) =>
        new() { OrganizationId = organizationId, Mode = PartyMasterModes.PartyService, SwitchedAt = at };

    public static PartyMasterMode EngineOwned(Guid organizationId) =>
        new() { OrganizationId = organizationId, Mode = PartyMasterModes.Engine };

    /// <summary>Hands the master to the Party service; returns false when that already happened.</summary>
    public bool SwitchToPartyService(DateTimeOffset at)
    {
        if (IsPartyService)
        {
            return false;
        }

        Mode = PartyMasterModes.PartyService;
        SwitchedAt = at;
        return true;
    }

    /// <summary>Development-only (runtime tests): the Engine owns the master again.</summary>
    public void ResetToEngineForTests()
    {
        if (!IsPartyService)
        {
            throw new DomainException("party.mode_unchanged", "The company's party master is already held by the Engine.");
        }

        Mode = PartyMasterModes.Engine;
        SwitchedAt = null;
    }
}
