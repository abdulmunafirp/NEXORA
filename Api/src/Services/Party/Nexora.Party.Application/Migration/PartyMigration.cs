using System.Text.Json;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.BuildingBlocks.Domain.Tax;
using Nexora.Contracts.IntegrationEvents.Parties;
using Nexora.Party.Application.Organizations;
using Nexora.Party.Application.Parties;
using Nexora.Party.Domain.Migration;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Migration;

/// <summary>
/// Whether this service owns a company's parties (Phase4_C1_Task_Plan.md §2.3). A company with a migration row must be
/// <c>Migrated</c>; a company without one is asked about once: when the Engine still holds Phase 2B parties for it, a
/// <c>Pending</c> row is recorded and writes are refused until the migration ran; otherwise the company is new and owned here.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyMasterOwnership(IPartyMigrationRepository migrations, IPartyMigrationSource source, TimeProvider time)
{
    public async Task<PartyMigrationRun> StateAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await migrations.GetAsync(organizationId, cancellationToken) is { } run)
        {
            return run;
        }

        var pending = (await source.ListCompaniesAsync(cancellationToken)).Any(c => c.OrganizationId == organizationId);
        await migrations.InsertIfMissingAsync(pending ? PartyMigrationRun.Pending(organizationId) : PartyMigrationRun.Born(organizationId, time.GetUtcNow()), cancellationToken);
        return (await migrations.GetAsync(organizationId, cancellationToken))!;
    }

    public async Task EnsureOwnedAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var run = await StateAsync(organizationId, cancellationToken);
        if (!run.IsMigrated)
        {
            throw new ConflictException(PartyErrors.NotMigrated,
                $"The company's Phase 2B parties are not migrated yet (state {run.State}). Run the party migration first (Administration › Party migration).");
        }
    }
}

/// <summary>Run the migration now (one company, or every company that is not migrated).</summary>
public sealed record RunPartyMigration(Guid? OrganizationId);

public sealed record GetPartyMigrationStatus;

/// <summary>The migration state of the session's company (the Masters screens show a banner while it is not migrated).</summary>
public sealed record GetPartyMasterMode;

public sealed record PartyMigrationDto(Guid OrganizationId, string? OrganizationCode, string? OrganizationName, string State, int SourceCount, int ImportedCount,
    bool ChecksumMatches, string? Differences, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, string? StartedBy, int Attempts);

public sealed record PartyMasterModeDto(Guid OrganizationId, string State, bool Migrated);

public sealed record PartyMigrationRunResultDto(IReadOnlyList<PartyMigrationDto> Companies);

/// <summary>
/// Imports a company's Phase 2B parties with the same ids and switches the Engine (PartyMaster.md §1.8, §2.3 / DB-4):
/// claim the company row → page the export and upsert → row hashes + checksum → <c>PartyMigration.Switch</c> →
/// <c>Migrated</c> and one <c>PartySnapshotV1</c> per party, or <c>Failed</c> with the differences (ids only). Idempotent.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class PartyMigrationRunner(
    IPartyMigrationSource source, IPartyMigrationRepository migrations, IPartyRepository parties, PartyOrganizationResolver organizations,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider time, ILogger<PartyMigrationRunner> logger)
{
    public const int PageSize = 500;

    /// <summary>Every company the Engine still holds, or one company. Returns the companies touched.</summary>
    public async Task<IReadOnlyList<Guid>> RunAsync(Guid? organizationId, string actor, CancellationToken cancellationToken)
    {
        var companies = (await source.ListCompaniesAsync(cancellationToken)).Select(c => c.OrganizationId).ToList();
        if (organizationId is { } only)
        {
            companies = companies.Contains(only) ? [only] : [];
        }

        foreach (var company in companies)
        {
            await RunCompanyAsync(company, actor, cancellationToken);
        }

        return companies;
    }

    private async Task RunCompanyAsync(Guid organizationId, string actor, CancellationToken cancellationToken)
    {
        if (await organizations.FindAsync(organizationId, cancellationToken) is null)
        {
            LogUnknownCompany(logger, organizationId);
            return;
        }

        await migrations.InsertIfMissingAsync(PartyMigrationRun.Pending(organizationId), cancellationToken);

        // The claim (Pending / Failed / stale Running → Running) is one conditional UPDATE, so a second runner skips the company.
        if (!await migrations.TryClaimAsync(organizationId, actor, time.GetUtcNow(), cancellationToken))
        {
            return;
        }

        PartyMigrationRun run;
        var hashes = new Dictionary<Guid, string>();
        var invalid = new List<object>();
        var sourceCount = 0;
        try
        {
            Guid? after = null;
            var seenGstins = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                var page = await source.ExportAsync(organizationId, after, PageSize, cancellationToken);
                sourceCount += page.Parties.Count;
                var existing = await parties.GetForImportAsync(organizationId, page.Parties.Select(p => p.Id).ToList(), cancellationToken);
                foreach (var row in page.Parties)
                {
                    hashes[row.Id] = PartyMigrationChecksum.RowHash(ToChecksumRow(row));
                    try
                    {
                        Import(organizationId, row, existing.GetValueOrDefault(row.Id), seenGstins);
                    }
                    catch (DomainException ex)
                    {
                        invalid.Add(new { partyId = row.Id, code = row.Code, error = ex.Code });
                    }
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
                parties.Clear();
                if (!page.HasMore || page.LastId is null)
                {
                    break;
                }

                after = page.LastId;
            }

            run = (await migrations.GetAsync(organizationId, cancellationToken))!;
            run.Imported(sourceCount, hashes.Count - invalid.Count);
            if (invalid.Count > 0)
            {
                await FailAsync(run, new { invalid }, cancellationToken);
                return;
            }

            var result = await source.SwitchAsync(organizationId, PartyMigrationChecksum.Combine(hashes), hashes, cancellationToken);
            if (result.Result is "Switched" or "AlreadySwitched")
            {
                run.Complete(time.GetUtcNow());
                await audit.RecordAsync(AuditEntry(organizationId, "parties.migration.completed", $"{sourceCount} Phase 2B parties migrated; the Engine switched the company to the Party service.",
                    sourceCount, run.Attempts), cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await PublishSnapshotsAsync(organizationId, cancellationToken);
            }
            else
            {
                await FailAsync(run, new { changed = result.ChangedIds, missing = result.MissingIds, extra = result.ExtraIds, engineCount = result.EngineCount }, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is DependencyUnavailableException or InvalidOperationException or ConflictException)
        {
            LogRunFailed(logger, organizationId, ex);
            parties.Clear();
            run = (await migrations.GetAsync(organizationId, cancellationToken))!;
            await FailAsync(run, new { error = ex.GetType().Name }, cancellationToken);
        }
    }

    private async Task FailAsync(PartyMigrationRun run, object differences, CancellationToken cancellationToken)
    {
        run.Fail(JsonSerializer.Serialize(differences), time.GetUtcNow());
        await audit.RecordAsync(AuditEntry(run.OrganizationId, "parties.migration.failed", "The Phase 2B party migration did not complete; the Engine keeps the party master.",
            run.SourceCount, run.Attempts), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Snapshots for the Engine projection (version 0 → current), in pages.</summary>
    private async Task PublishSnapshotsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var ids = await parties.ListIdsAsync(organizationId, cancellationToken);
        foreach (var chunk in ids.Chunk(PageSize))
        {
            foreach (var party in await parties.GetManyAsync(organizationId, chunk, cancellationToken))
            {
                await publisher.PublishAsync(PartyRules.SnapshotEvent(party));
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    private void Import(Guid organizationId, ExportedParty row, PartyEntity? existing, HashSet<string> seenGstins)
    {
        var details = ToDetails(row, existing, seenGstins);
        var addresses = row.Addresses.Select(a => new PartyAddressInput(a.TypeCode, new AddressDetails(a.Line1, a.Line2, a.City, a.Region, a.PostalCode, a.CountryCode))).ToList();
        if (existing is null)
        {
            var party = PartyEntity.Create(row.Id, organizationId, details);
            party.ReplaceAddresses(addresses);
            party.ImportActive(row.Active);
            parties.Add(party);
            return;
        }

        var before = PartyRules.Snapshot(existing);
        existing.Update(details);
        parties.RemoveAddresses(existing.ReplaceAddresses(addresses));
        existing.ImportActive(row.Active);
        var (_, changed) = AuditChanges.Diff(before, PartyRules.Snapshot(existing));
        if (changed is { Count: > 0 })
        {
            existing.NextVersion();
        }
    }

    /// <summary>
    /// 2B → Party mapping (§1.8 step 2a): suppliers get supplier type <c>Trade</c> (kept when already edited); a tax id that is a
    /// valid GSTIN becomes the GSTIN (state and PAN derived, registration <c>Registered</c>) unless an earlier active party of
    /// the company already holds it; anything else is the other tax id. A phone longer than a mobile number goes to the notes.
    /// </summary>
    private static PartyDetails ToDetails(ExportedParty row, PartyEntity? existing, HashSet<string> seenGstins)
    {
        var taxId = row.TaxId?.Trim();
        var gstin = GstinValidator.Normalize(taxId) is { } candidate && GstinValidator.IsValid(candidate) && (!row.Active || seenGstins.Add(candidate)) ? candidate : null;
        var phone = row.Phone?.Trim();
        var mobileFits = phone is null || (phone.Length <= PartyEntity.MobileMaxLength && phone.All(c => char.IsAsciiDigit(c) || c is '+' or ' '));
        var receivable = row.ControlAccounts.Where(a => a.Kind == PartyControlKinds.Receivable).OrderBy(a => a.IsDefault ? 0 : 1).ThenBy(a => a.SortOrder).Select(a => a.LedgerAccountId).ToList();
        var payable = row.ControlAccounts.Where(a => a.Kind == PartyControlKinds.Payable).OrderBy(a => a.IsDefault ? 0 : 1).ThenBy(a => a.SortOrder).Select(a => a.LedgerAccountId).ToList();
        return new PartyDetails(
            row.Code, row.Name, existing?.DisplayName, row.PartyType, PartyTypes.IsSupplier(row.PartyType) ? existing?.SupplierType ?? SupplierTypes.Trade : null, row.Category,
            row.Email, mobileFits ? phone : null, mobileFits ? existing?.Notes : $"Phone: {phone}",
            gstin is null ? existing?.RegistrationType is { } kept && !RegistrationTypes.NeedsGstin(kept) ? kept : RegistrationTypes.Unregistered : RegistrationTypes.Registered,
            gstin, null, gstin is null ? existing?.StateCode : null, gstin is null ? taxId : null,
            new PartyTermsDetails(row.CreditDays, existing?.Terms.CreditLimit, existing?.Terms.DefaultPaymentMode, existing?.Terms.EarlyDiscountPercent, existing?.Terms.EarlyDiscountDays),
            receivable.FirstOrDefault() is { } r && r != Guid.Empty ? r : null, payable.FirstOrDefault() is { } p && p != Guid.Empty ? p : null,
            receivable, payable, existing?.Contacts.OrderBy(c => c.SortOrder).Select(c => new PartyContactDetails(c.Name, c.Role, c.Mobile, c.Email, c.IsPrimary)).ToList(),
            existing?.BranchUnitIds);
    }

    public static PartyChecksumRow ToChecksumRow(ExportedParty row) =>
        new(row.Id, row.Code, row.Name, row.PartyType, row.Category, row.TaxId, row.Email, row.Phone, row.CreditDays, row.Active,
            row.ControlAccounts.Select(a => new PartyChecksumAccount(a.Kind, a.LedgerAccountId, a.IsDefault)).ToList(),
            row.Addresses.Select(a => new PartyChecksumAddress(a.TypeCode, a.Line1, a.Line2, a.City, a.Region, a.PostalCode, a.CountryCode)).ToList());

    private static AuditEntry AuditEntry(Guid organizationId, string action, string summary, int count, int attempt) => new()
    {
        Category = AuditCategories.Security,
        Action = action,
        Summary = summary,
        EntityType = "PartyMigration",
        EntityId = organizationId.ToString(),
        NewValues = new Dictionary<string, object?> { ["parties"] = count, ["attempt"] = attempt },
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party migration: company {OrganizationId} is unknown to User Administration; skipped.")]
    private static partial void LogUnknownCompany(ILogger logger, Guid organizationId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Party migration of company {OrganizationId} failed.")]
    private static partial void LogRunFailed(ILogger logger, Guid organizationId, Exception exception);
}

public static class RunPartyMigrationHandler
{
    public static async Task<PartyMigrationRunResultDto> Handle(RunPartyMigration command, PartyMigrationRunner runner, IPartyMigrationRepository migrations,
        PartyOrganizationResolver organizations, ICurrentUser user, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Security,
            Action = "parties.migration.run",
            Summary = command.OrganizationId is null ? "Party migration started for every company." : "Party migration started for one company.",
            EntityType = "PartyMigration",
            EntityId = command.OrganizationId?.ToString() ?? "all",
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var touched = await runner.RunAsync(command.OrganizationId, user.UserId ?? "unknown", cancellationToken);
        var rows = (await migrations.ListAsync(cancellationToken)).Where(r => touched.Contains(r.OrganizationId) || r.OrganizationId == command.OrganizationId).ToList();
        return new PartyMigrationRunResultDto(await PartyMigrationViews.ToDtosAsync(rows, organizations, cancellationToken));
    }
}

public static class GetPartyMigrationStatusHandler
{
    public static async Task<IReadOnlyList<PartyMigrationDto>> Handle(GetPartyMigrationStatus query, IPartyMigrationRepository migrations, PartyOrganizationResolver organizations,
        CancellationToken cancellationToken) =>
        await PartyMigrationViews.ToDtosAsync(await migrations.ListAsync(cancellationToken), organizations, cancellationToken);
}

public static class GetPartyMasterModeHandler
{
    public static async Task<PartyMasterModeDto> Handle(GetPartyMasterMode query, CompanyGuard guard, PartyMasterOwnership ownership, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var run = await ownership.StateAsync(company.Id, cancellationToken);
        return new PartyMasterModeDto(company.Id, run.State, run.IsMigrated);
    }
}

/// <summary>
/// Development-only hook (Phase4_C1_Task_Plan.md §5, the counterpart of the Engine's engine-mode hook): the session's company
/// is no longer owned here, so the runtime tests can migrate it again. The controller answers 404 unless
/// <c>Harness:Enabled</c> is true and the environment is Development.
/// </summary>
public sealed record ReopenPartyMigrationForTests;

public static class ReopenPartyMigrationForTestsHandler
{
    public static async Task<PartyMasterModeDto> Handle(ReopenPartyMigrationForTests command, CompanyGuard guard, IPartyMigrationRepository migrations, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        await migrations.InsertIfMissingAsync(PartyMigrationRun.Pending(company.Id), cancellationToken);
        var run = (await migrations.GetAsync(company.Id, cancellationToken))!;
        run.ReopenForTests();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PartyMasterModeDto(company.Id, run.State, run.IsMigrated);
    }
}

internal static class PartyMigrationViews
{
    public static async Task<IReadOnlyList<PartyMigrationDto>> ToDtosAsync(IReadOnlyList<PartyMigrationRun> runs, PartyOrganizationResolver organizations, CancellationToken cancellationToken)
    {
        var result = new List<PartyMigrationDto>();
        foreach (var run in runs)
        {
            var org = await organizations.FindAsync(run.OrganizationId, cancellationToken);
            result.Add(new PartyMigrationDto(run.OrganizationId, org?.Code, org?.Name, run.State, run.SourceCount, run.ImportedCount, run.ChecksumMatches, run.Differences,
                run.StartedAt, run.CompletedAt, run.StartedBy, run.Attempts));
        }

        return result.OrderBy(r => r.OrganizationCode, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
