using Microsoft.Extensions.Logging;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Parties;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Error codes of the party-master hand-over (Phase 4 C1, PartyMaster.md §1.8).</summary>
public static class PartyMasterErrors
{
    /// <summary>410: the company's parties are maintained by the Party service.</summary>
    public const string Moved = "party.moved";
}

/// <summary>A company the Engine still holds the party master for, with its party count.</summary>
public sealed record MigrationCompanyFacts(Guid OrganizationId, int PartyCount);

/// <summary>Whether journal lines or open items refer to a party, per side.</summary>
public sealed record PartyUsageFacts(bool Used, bool UsedAsCustomer, bool UsedAsSupplier);

/// <summary>The database transaction of a Phase 2B party write or a switch (the mode row stays locked until commit).</summary>
public interface IPartyMasterTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Persistence of the party-master mode, the migration export and the Party service projection.</summary>
public interface IPartyMasterStore
{
    Task<IPartyMasterTransaction> BeginAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Inside the transaction: creates the company's mode row when missing (<c>Engine</c> when it has Phase 2B parties,
    /// <c>PartyService</c> otherwise) and locks it – <c>FOR SHARE</c> for a Phase 2B write, <c>FOR UPDATE</c> for the switch
    /// – so a write and the switch never interleave. Returns the mode.
    /// </summary>
    Task<string> LockModeAsync(Guid organizationId, bool exclusive, CancellationToken cancellationToken);

    /// <summary>The company's mode without a lock or a write (missing row: <c>Engine</c> when it has parties).</summary>
    Task<string> ModeAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The mode row (tracked), or null.</summary>
    Task<PartyMasterMode?> GetAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(PartyMasterMode mode);

    /// <summary>Companies whose master is still the Engine and that hold at least one party.</summary>
    Task<IReadOnlyList<MigrationCompanyFacts>> ListEngineCompaniesAsync(CancellationToken cancellationToken);

    /// <summary>A page of the company's parties in id order, with addresses and control accounts (not tracked).</summary>
    Task<IReadOnlyList<Party>> ExportPageAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>A party by id with its control accounts (tracked), whatever its company, or null.</summary>
    Task<Party?> GetForProjectionAsync(Guid partyId, CancellationToken cancellationToken);

    Task<PartyUsageFacts> UsageAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken);

    /// <summary>
    /// Development-only (runtime tests PM-12 / PM-13): the Engine owns the company's master again. The database guard allows
    /// this one change only inside a transaction that sets the harness flag; committed immediately.
    /// </summary>
    Task ResetToEngineForTestsAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// The mode check of the Phase 2B party endpoints (PartyMaster.md §1.8 / E-C1-1): once the Party service owns a company's
/// master, create / update / status / tax-id answer 410 <c>party.moved</c> and no Phase 2B party event is published.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyMasterGuard(IPartyMasterStore store)
{
    /// <summary>Opens the write transaction and holds the company's mode row (shared) until it commits.</summary>
    public async Task<IPartyMasterTransaction> BeginEngineWriteAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var transaction = await store.BeginAsync(cancellationToken);
        try
        {
            if (await store.LockModeAsync(organizationId, exclusive: false, cancellationToken) == PartyMasterModes.PartyService)
            {
                throw Moved();
            }

            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    /// <summary>Read-side check (the full tax id is no longer served here once the master moved).</summary>
    public async Task EnsureEngineOwnsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await store.ModeAsync(organizationId, cancellationToken) == PartyMasterModes.PartyService)
        {
            throw Moved();
        }
    }

    public static GoneException Moved() =>
        new(PartyMasterErrors.Moved, "Customers and suppliers of this company are maintained in Masters › Customers / Suppliers. This Phase 2B endpoint no longer changes them.");
}

/// <summary>
/// Development-only hook (Phase4_C1_Task_Plan.md §5, P2B-Q13 harness rule): the session's company goes back to
/// <c>Engine</c> mode so the runtime tests can create Phase 2B parties and migrate them. The controller answers 404 unless
/// <c>Harness:Enabled</c> is true and the environment is Development.
/// </summary>
public sealed record ResetPartyMasterForTests;

public sealed record PartyMasterModeDto(Guid OrganizationId, string Mode);

public static class ResetPartyMasterForTestsHandler
{
    public static async Task<PartyMasterModeDto> Handle(ResetPartyMasterForTests command, Organizations.FinancialEntityGuard guard, IPartyMasterStore store, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await store.ResetToEngineForTestsAsync(company.Id, cancellationToken);
        return new PartyMasterModeDto(company.Id, await store.ModeAsync(company.Id, cancellationToken));
    }
}

/// <summary>gRPC <c>PartyMigration.ListCompanies</c>.</summary>
public sealed record ListMigrationCompanies;

/// <summary>gRPC <c>PartyMigration.Export</c>: a page of a company's parties in id order.</summary>
public sealed record ExportEngineParties(Guid OrganizationId, Guid? AfterId, int Limit)
{
    public const int MaxLimit = 1000;
}

public sealed record ExportEnginePartiesResult(IReadOnlyList<Party> Parties, bool HasMore, Guid? LastId, string Mode);

/// <summary>gRPC <c>PartyMigration.Switch</c>: compare the Party service's row hashes and hand the company over.</summary>
public sealed record SwitchPartyMaster(Guid OrganizationId, string Checksum, IReadOnlyDictionary<Guid, string> RowHashes);

public sealed record SwitchPartyMasterResult(string Result, IReadOnlyList<Guid> ChangedIds, IReadOnlyList<Guid> MissingIds, IReadOnlyList<Guid> ExtraIds, int EngineCount);

/// <summary>Results of <see cref="SwitchPartyMaster"/>.</summary>
public static class SwitchResults
{
    public const string Switched = "Switched";
    public const string AlreadySwitched = "AlreadySwitched";
    public const string Mismatch = "Mismatch";
}

/// <summary>gRPC <c>PartyUsage.Get</c>.</summary>
public sealed record GetEnginePartyUsage(Guid OrganizationId, Guid PartyId);

public static class ListMigrationCompaniesHandler
{
    public static Task<IReadOnlyList<MigrationCompanyFacts>> Handle(ListMigrationCompanies query, IPartyMasterStore store, CancellationToken cancellationToken) =>
        store.ListEngineCompaniesAsync(cancellationToken);
}

public static class ExportEnginePartiesHandler
{
    public static async Task<ExportEnginePartiesResult> Handle(ExportEngineParties query, IPartyMasterStore store, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(query.Limit, 1, ExportEngineParties.MaxLimit);
        var page = await store.ExportPageAsync(query.OrganizationId, query.AfterId, limit + 1, cancellationToken);
        var rows = page.Take(limit).ToList();
        return new ExportEnginePartiesResult(rows, page.Count > limit, rows.Count == 0 ? null : rows[^1].Id, await store.ModeAsync(query.OrganizationId, cancellationToken));
    }
}

/// <summary>
/// The switch (Phase4_C1_Task_Plan.md §2.3): under the exclusive lock of the company's mode row, every Engine party's row
/// hash is recomputed and compared with the Party service's import. Equal → <c>PartyService</c> (final); different → nothing
/// changes and the differences (ids only) go back, so the Engine keeps accepting Phase 2B writes until a rerun matches.
/// </summary>
public static partial class SwitchPartyMasterHandler
{
    public static async Task<SwitchPartyMasterResult> Handle(
        SwitchPartyMaster command, IPartyMasterStore store, IUnitOfWork unitOfWork, TimeProvider time, ILogger<SwitchPartyMaster> logger, CancellationToken cancellationToken)
    {
        await using var transaction = await store.BeginAsync(cancellationToken);
        var mode = await store.LockModeAsync(command.OrganizationId, exclusive: true, cancellationToken);
        var engine = new Dictionary<Guid, string>();
        Guid? after = null;
        while (true)
        {
            var page = await store.ExportPageAsync(command.OrganizationId, after, 1000, cancellationToken);
            foreach (var party in page)
            {
                engine[party.Id] = PartyMigrationChecksum.RowHash(ChecksumRow(party));
            }

            if (page.Count < 1000)
            {
                break;
            }

            after = page[^1].Id;
        }

        if (mode == PartyMasterModes.PartyService)
        {
            return new SwitchPartyMasterResult(SwitchResults.AlreadySwitched, [], [], [], engine.Count);
        }

        var changed = engine.Where(e => command.RowHashes.TryGetValue(e.Key, out var hash) && !string.Equals(hash, e.Value, StringComparison.OrdinalIgnoreCase)).Select(e => e.Key).ToList();
        var missing = engine.Keys.Where(id => !command.RowHashes.ContainsKey(id)).ToList();
        var extra = command.RowHashes.Keys.Where(id => !engine.ContainsKey(id)).ToList();
        if (changed.Count > 0 || missing.Count > 0 || extra.Count > 0
            || !string.Equals(PartyMigrationChecksum.Combine(engine), command.Checksum, StringComparison.OrdinalIgnoreCase))
        {
            LogMismatch(logger, command.OrganizationId, changed.Count, missing.Count, extra.Count);
            return new SwitchPartyMasterResult(SwitchResults.Mismatch, changed, missing, extra, engine.Count);
        }

        var row = await store.GetAsync(command.OrganizationId, cancellationToken);
        if (row is null)
        {
            store.Add(PartyMasterMode.Switched(command.OrganizationId, time.GetUtcNow()));
        }
        else
        {
            row.SwitchToPartyService(time.GetUtcNow());
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogSwitched(logger, command.OrganizationId, engine.Count);
        return new SwitchPartyMasterResult(SwitchResults.Switched, [], [], [], engine.Count);
    }

    /// <summary>The fields the migration compares, exactly as the Party service builds them from the export.</summary>
    public static PartyChecksumRow ChecksumRow(Party party)
    {
        ArgumentNullException.ThrowIfNull(party);
        return new PartyChecksumRow(party.Id, party.Code, party.Name, party.PartyType, party.Category, party.TaxId, party.Email, party.Phone, party.CreditDays, party.Active,
            party.ControlAccounts.Select(a => new PartyChecksumAccount(a.ControlKind, a.LedgerAccountId, a.LedgerAccountId == party.ControlAccountFor(a.ControlKind))).ToList(),
            party.Addresses.Select(a => new PartyChecksumAddress(a.AddressTypeCode, a.Address.Line1, Text(a.Address.Line2), Text(a.Address.City), Text(a.Address.Region),
                Text(a.Address.PostalCode), Text(a.Address.CountryCode))).ToList());
    }

    private static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;

    [LoggerMessage(Level = LogLevel.Information, Message = "Party master of company {OrganizationId} switched to the Party service ({Count} parties verified).")]
    private static partial void LogSwitched(ILogger logger, Guid organizationId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party master switch of company {OrganizationId} refused: {Changed} changed, {Missing} missing, {Extra} unknown parties. The Engine keeps the master.")]
    private static partial void LogMismatch(ILogger logger, Guid organizationId, int changed, int missing, int extra);
}

public static class GetEnginePartyUsageHandler
{
    public static Task<PartyUsageFacts> Handle(GetEnginePartyUsage query, IPartyMasterStore store, CancellationToken cancellationToken) =>
        store.UsageAsync(query.OrganizationId, query.PartyId, cancellationToken);
}

/// <summary>
/// The Engine's party projection (Phase4_Database_Design.md §4.1): applies a <c>PartySnapshotV1</c> when its version is
/// higher than the one held (duplicates and out-of-order snapshots change nothing). Tax id, e-mail and phone stay frozen. The
/// Party service publishes the Phase 2B party events; the Engine re-publishes only <c>PartyUpdatedV1</c>, when a snapshot changed
/// an existing party's type or category: Reporting re-reads those fields from the Engine and must not read them before the
/// projection holds them (G3-C1 R-C1, Phase4_C2_Task_Plan.md FU-1). A company without a mode row gets
/// <c>PartyService</c>; a snapshot for a company the Engine still owns is a defect and is skipped with a warning.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class PartySnapshotHandler(
    IPartyMasterStore store, IPartyRepository parties, IDataScope dataScope, IIntegrationEventPublisher publisher, IUnitOfWork unitOfWork, TimeProvider time,
    ILogger<PartySnapshotHandler> logger)
{
    public const string Actor = "system:party-projection";

    public async Task Handle(PartySnapshotV1 snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.OrganizationId is not { } organizationId)
        {
            LogNoCompany(logger, snapshot.PartyId);
            return;
        }

        // No user: the event names the company, and the party is checked against it below (as the accounting event consumer does).
        using var system = dataScope.IgnoreDataScope("party snapshot: no user; the event names the company");
        using var actor = SystemActor.Enter(Actor);
        var mode = await store.GetAsync(organizationId, cancellationToken);
        if (mode is null)
        {
            store.Add(PartyMasterMode.Switched(organizationId, time.GetUtcNow()));
        }
        else if (!mode.IsPartyService)
        {
            LogEngineOwned(logger, snapshot.PartyId, organizationId);
            return;
        }

        var party = await store.GetForProjectionAsync(snapshot.PartyId, cancellationToken);
        var before = party is null ? ((string Type, string? Category)?)null : (party.PartyType, party.Category);
        if (party is null)
        {
            party = Party.CreateProjection(snapshot.PartyId, organizationId);
            parties.Add(party);
        }
        else if (party.OrganizationId != organizationId)
        {
            LogOtherCompany(logger, snapshot.PartyId, organizationId);
            return;
        }

        var details = new PartyDetails(snapshot.Code, snapshot.Name, snapshot.PartyType, snapshot.Category, null, null, null, snapshot.CreditDays,
            snapshot.DefaultReceivableAccountId, snapshot.DefaultPayableAccountId, snapshot.ReceivableAccountIds, snapshot.PayableAccountIds);
        var applied = party.ApplySnapshot(snapshot.Version, details, snapshot.SupplierType, snapshot.Active);
        if (applied && before is { } previous)
        {
            var changed = new List<string>();
            if (!string.Equals(previous.Type, party.PartyType, StringComparison.Ordinal))
            {
                changed.Add("partyType");
            }

            if (!string.Equals(previous.Category, party.Category, StringComparison.Ordinal))
            {
                changed.Add("category");
            }

            if (changed.Count > 0)
            {
                // Same transaction as the projection (outbox): Reporting's re-read can only see the new values.
                await publisher.PublishAsync(new PartyUpdatedV1(party.Id, party.Code, party.Name, changed) { OrganizationId = organizationId });
            }
        }

        if (applied || mode is null)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Party snapshot for {PartyId} has no company and was ignored.")]
    private static partial void LogNoCompany(ILogger logger, Guid partyId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party snapshot for {PartyId} ignored: the Engine still owns the party master of company {OrganizationId}.")]
    private static partial void LogEngineOwned(ILogger logger, Guid partyId, Guid organizationId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Party snapshot for {PartyId} ignored: the party belongs to another company than {OrganizationId}.")]
    private static partial void LogOtherCompany(ILogger logger, Guid partyId, Guid organizationId);
}
