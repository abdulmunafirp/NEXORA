using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Party.Application;
using Nexora.Party.Domain.Kyc;
using Nexora.Party.Domain.Migration;
using Nexora.Party.Domain.Organizations;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyRepository(PartyDbContext context) : IPartyRepository
{
    private static readonly SortMap<PartyEntity> Sort = new SortMap<PartyEntity>()
        .Add(PartySortFields.Code, p => p.Code)
        .Add(PartySortFields.Name, p => p.Name)
        .Add(PartySortFields.PartyType, p => p.PartyType)
        .Add(PartySortFields.Category, p => p.Category ?? string.Empty)
        .Add(PartySortFields.Active, p => p.Active);

    public Task<PartyEntity?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        Full(context.Parties).FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PartyEntity>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await Full(context.Parties.AsNoTracking()).AsSplitQuery().Where(p => p.OrganizationId == organizationId && ids.Contains(p.Id)).ToListAsync(cancellationToken);

    public Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();
        return context.Parties.AnyAsync(p => p.OrganizationId == organizationId && p.Code.ToLower() == lower && (exceptId == null || p.Id != exceptId), cancellationToken);
    }

    public Task<bool> ActiveGstinExistsAsync(Guid organizationId, string gstin, Guid? exceptId, CancellationToken cancellationToken) =>
        context.Parties.AnyAsync(p => p.OrganizationId == organizationId && p.Active && p.Gstin == gstin && (exceptId == null || p.Id != exceptId), cancellationToken);

    public Task<bool> WalkInExistsAsync(Guid organizationId, Guid? unitId, CancellationToken cancellationToken) =>
        context.Parties.AnyAsync(p => p.OrganizationId == organizationId && p.IsWalkIn && p.WalkInUnitId == unitId, cancellationToken);

    public async Task<PagedResult<PartyEntity>> SearchAsync(PartySearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = Filter(context.Parties.AsNoTracking().Include(p => p.Terms), search.OrganizationId, search.Side, search.SupplierType, search.VisibleUnitIds);
        if (SearchPatterns.Contains(search.Search) is { } text)
        {
            query = query.Where(p => EF.Functions.ILike(p.Code, text, "\\") || EF.Functions.ILike(p.Name, text, "\\") || EF.Functions.ILike(p.DisplayName, text, "\\")
                                     || EF.Functions.ILike(p.Category ?? string.Empty, text, "\\") || EF.Functions.ILike(p.Mobile ?? string.Empty, text, "\\"));
        }

        query = search.Category is { Length: > 0 } category ? query.Where(p => p.Category != null && p.Category.ToLower() == category.ToLower()) : query;
        query = search.Active is { } active ? query.Where(p => p.Active == active) : query;
        var total = await query.LongCountAsync(cancellationToken);
        var items = await Sort.Apply(query, search.SortBy, PartySortFields.Code, search.Descending)
            .ThenBy(p => p.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<PartyEntity>(items, search.PageNumber, search.PageSize, total);
    }

    public async Task<IReadOnlyList<PartyEntity>> LookupAsync(Guid organizationId, string? text, string? side, string? supplierType, Guid? unitId, bool includeInactive, int take,
        IReadOnlyList<Guid>? visibleUnitIds, CancellationToken cancellationToken)
    {
        var query = Filter(Full(context.Parties.AsNoTracking()).AsSplitQuery(), organizationId, side, supplierType, visibleUnitIds);
        query = includeInactive ? query : query.Where(p => p.Active);
        query = unitId is { } unit ? query.Where(p => !p.BranchAccess.Any() || p.BranchAccess.Any(b => b.UnitId == unit)) : query;
        if (!string.IsNullOrWhiteSpace(text))
        {
            var escaped = text.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
            query = query.Where(p => EF.Functions.Like(p.Code.ToLower(), escaped + "%", "\\") || EF.Functions.Like(p.Name.ToLower(), "%" + escaped + "%", "\\")
                                     || EF.Functions.Like(p.DisplayName.ToLower(), "%" + escaped + "%", "\\"));
        }

        return await query.OrderBy(p => p.Name).ThenBy(p => p.Code).Take(take).ToListAsync(cancellationToken);
    }

    public async Task<long> NextCodeValueAsync(Guid organizationId, string sequenceKey, CancellationToken cancellationToken)
    {
        // Row lock inside the caller's transaction (design §3.10): the row is created on first use.
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO party.party_code_sequences (organization_id, sequence_key, next_value) VALUES ({organizationId}, {sequenceKey}, 1) ON CONFLICT DO NOTHING",
            cancellationToken);
        // Not composed (no SingleAsync): PostgreSQL does not accept an UPDATE ... RETURNING inside a sub-select.
        var values = await context.Database.SqlQuery<long>(
                $"UPDATE party.party_code_sequences SET next_value = next_value + 1 WHERE organization_id = {organizationId} AND sequence_key = {sequenceKey} RETURNING next_value - 1 AS \"Value\"")
            .ToListAsync(cancellationToken);
        return values.Single();
    }

    public async Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken) =>
        await context.Set<AddressType>().AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> WithVerifiedKycAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        partyIds.Count == 0
            ? new HashSet<Guid>()
            : (await context.PartyKyc.AsNoTracking().Where(k => partyIds.Contains(k.PartyId) && k.Active && k.VerifiedAt != null).Select(k => k.PartyId).Distinct()
                .ToListAsync(cancellationToken)).ToHashSet();

    public async Task<IReadOnlyDictionary<Guid, PartyEntity>> GetForImportAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, PartyEntity>()
            : await Full(context.Parties).AsSplitQuery().Where(p => p.OrganizationId == organizationId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListIdsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().Where(p => p.OrganizationId == organizationId).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(cancellationToken);

    public void Add(PartyEntity party) => context.Parties.Add(party);

    public void RemoveAddresses(IEnumerable<Address> addresses) => context.Set<Address>().RemoveRange(addresses);

    public void ExpectVersion(PartyEntity party, uint rowVersion) => context.Entry(party).Property(nameof(PartyEntity.RowVersion)).OriginalValue = rowVersion;

    public void Clear() => context.ChangeTracker.Clear();

    private static IQueryable<PartyEntity> Full(IQueryable<PartyEntity> query) =>
        query.Include(p => p.Terms).Include(p => p.Addresses).Include(p => p.ControlAccounts).Include(p => p.Contacts).Include(p => p.BranchAccess);

    /// <summary>
    /// Company, side (<c>Both</c> parties match either side), supplier type and the branch restriction: a party without
    /// restriction rows is visible to everyone; otherwise one of the user's units must be listed (PartyMaster.md §1.6).
    /// </summary>
    private static IQueryable<PartyEntity> Filter(IQueryable<PartyEntity> query, Guid organizationId, string? side, string? supplierType, IReadOnlyList<Guid>? visibleUnitIds)
    {
        query = query.Where(p => p.OrganizationId == organizationId);
        query = side switch
        {
            PartyTypes.Customer => query.Where(p => p.PartyType == PartyTypes.Customer || p.PartyType == PartyTypes.Both),
            PartyTypes.Supplier => query.Where(p => p.PartyType == PartyTypes.Supplier || p.PartyType == PartyTypes.Both),
            _ => query,
        };
        query = supplierType is { Length: > 0 } st ? query.Where(p => p.SupplierType == st) : query;
        if (visibleUnitIds is { } units)
        {
            var list = units.ToList();
            query = query.Where(p => !p.BranchAccess.Any() || p.BranchAccess.Any(b => list.Contains(b.UnitId)));
        }

        return query;
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class KycRepository(PartyDbContext context) : IKycRepository
{
    public async Task<IReadOnlyList<KycDocumentType>> ListTypesAsync(CancellationToken cancellationToken) =>
        await context.KycDocumentTypes.AsNoTracking().OrderBy(t => t.Code).ToListAsync(cancellationToken);

    public Task<KycDocumentType?> GetTypeAsync(Guid id, CancellationToken cancellationToken) =>
        context.KycDocumentTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PartyKyc>> ListAsync(Guid partyId, bool track, CancellationToken cancellationToken)
    {
        var query = track ? context.PartyKyc.AsTracking() : context.PartyKyc.AsNoTracking();
        return await query.Where(k => k.PartyId == partyId).OrderByDescending(k => k.Active).ThenByDescending(k => k.CreatedAt).ToListAsync(cancellationToken);
    }

    public void Add(PartyKyc kyc) => context.PartyKyc.Add(kyc);
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyMigrationRepository(PartyDbContext context) : IPartyMigrationRepository
{
    public Task<PartyMigrationRun?> GetAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.Migrations.FirstOrDefaultAsync(r => r.OrganizationId == organizationId, cancellationToken);

    public async Task<IReadOnlyList<PartyMigrationRun>> ListAsync(CancellationToken cancellationToken) =>
        await context.Migrations.AsNoTracking().ToListAsync(cancellationToken);

    public void Add(PartyMigrationRun run) => context.Migrations.Add(run);

    public async Task InsertIfMissingAsync(PartyMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO party.party_migrations (organization_id, state, source_count, imported_count, checksum_matches, completed_at, started_by, attempts)
            VALUES ({run.OrganizationId}, {run.State}, 0, 0, {run.ChecksumMatches}, {run.CompletedAt}, {run.StartedBy}, 0)
            ON CONFLICT (organization_id) DO NOTHING
            """,
            cancellationToken);
    }

    public async Task<bool> TryClaimAsync(Guid organizationId, string actor, DateTimeOffset at, CancellationToken cancellationToken) =>
        await context.Database.ExecuteSqlAsync(
            $"""
            UPDATE party.party_migrations
               SET state = 'Running', started_by = {actor}, started_at = {at}, completed_at = NULL, differences = NULL, checksum_matches = false, attempts = attempts + 1
             WHERE organization_id = {organizationId}
               AND (state IN ('Pending', 'Failed', 'Migrated') OR (state = 'Running' AND started_at < {at.AddMinutes(-15)}))
            """,
            cancellationToken) == 1;
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyOrganizationRepository(PartyDbContext context) : IPartyOrganizationRepository
{
    public Task<PartyOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(PartyOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(PartyOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO party.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }
}
