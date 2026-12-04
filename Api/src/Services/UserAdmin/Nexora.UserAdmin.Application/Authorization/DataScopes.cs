using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Permission keys of data scopes (DataAccessScopes.md §1.4).</summary>
public static class DataScopePermissions
{
    public const string View = "admin.data-scope.view";
    public const string Edit = "admin.data-scope.edit";
}

/// <summary>One scope row as requested by the client.</summary>
public sealed record DataScopeEntryRequest(string ScopeType, Guid? UnitId, bool? IncludeDescendants);

/// <summary>One stored scope row with the unit's facts for display.</summary>
public sealed record DataScopeEntryDto(string ScopeType, Guid? UnitId, string? UnitCode, string? UnitName, bool? UnitActive, bool IncludeDescendants);

/// <summary>A unit the scope allows.</summary>
public sealed record ScopeUnitDto(Guid Id, string Code, string Name);

/// <summary>What the rows mean: the effective access in the organisation (summary for the UI).</summary>
public sealed record EffectiveDataScopeDto(bool AllUnits, IReadOnlyList<ScopeUnitDto> Units, bool OwnOnly, bool AssignedOnly);

/// <summary>A user's data scope in one organisation (<c>GET/PUT /api/v1/users/{id}/data-scopes</c>).</summary>
public sealed record UserDataScopesDto(Guid UserId, Guid OrganizationId, IReadOnlyList<DataScopeEntryDto> Scopes, EffectiveDataScopeDto Effective);

/// <summary>
/// The effective data scope used for enforcement (DataAccessScopes.md §1.2). <see cref="Granted"/> is false when the user
/// may see nothing in the organisation (fail closed). <see cref="UnitIds"/> lists the active units the user may use: with
/// <see cref="AllUnits"/> every active unit of the organisation (so writes can be checked against it).
/// </summary>
public sealed record EffectiveDataScope(bool Granted, bool AllUnits, IReadOnlyList<Guid> UnitIds, bool OwnOnly, bool AssignedOnly, bool SystemAdministrator)
{
    public static EffectiveDataScope None { get; } = new(false, false, [], false, false, false);
}

public sealed record GetUserDataScopes(Guid UserId, Guid OrganizationId);

/// <summary>Replaces the user's scope rows in one organisation (DataAccessScopes.md §1.1 step 1).</summary>
public sealed record ReplaceUserDataScopes(Guid UserId, Guid OrganizationId, IReadOnlyList<DataScopeEntryRequest> Scopes);

public sealed class ReplaceUserDataScopesValidator : AbstractValidator<ReplaceUserDataScopes>
{
    public const int MaxEntries = 100;

    public ReplaceUserDataScopesValidator()
    {
        RuleFor(c => c.UserId).NotEmpty();
        RuleFor(c => c.OrganizationId).NotEmpty();
        RuleFor(c => c.Scopes).NotNull().Must(s => s is null || s.Count <= MaxEntries).WithMessage($"At most {MaxEntries} scope rows.");
        RuleForEach(c => c.Scopes).ChildRules(entry =>
        {
            entry.RuleFor(e => e.ScopeType).Must(t => DataScopeTypes.Normalise(t) is not null)
                .WithErrorCode("data_scope.type_invalid").WithMessage("Scope type must be Unit, OwnRecords or AssignedRecords.");
            entry.RuleFor(e => e.UnitId).NotEmpty().When(e => DataScopeTypes.Normalise(e.ScopeType) == DataScopeTypes.Unit)
                .WithErrorCode("data_scope.unit_required").WithMessage("A Unit scope needs a unit.");
            entry.RuleFor(e => e.UnitId).Null().When(e => DataScopeTypes.Normalise(e.ScopeType) is DataScopeTypes.OwnRecords or DataScopeTypes.AssignedRecords)
                .WithErrorCode("data_scope.unit_not_allowed").WithMessage("Only a Unit scope has a unit.");
        });
    }
}

/// <summary>
/// Computes effective data scopes (DataAccessScopes.md §1.2). No rows → whole organisation (Q7); Unit rows are combined
/// with OR and expanded to their active descendants when requested; inactive units are ignored (all listed units
/// inactive → an empty unit set, fail closed); OwnRecords / AssignedRecords restrict further.
/// </summary>
public sealed class DataScopeService(IAuthorizationRepository repository, IUserRepository users, IOrganizationLookup organizations)
{
    public async Task<EffectiveDataScope> GetAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(userId, cancellationToken);
        if (user is not { Active: true } || user.Organizations.All(o => o.OrganizationId != organizationId)
            || await organizations.FindByIdAsync(organizationId, cancellationToken) is not { Active: true })
        {
            return EffectiveDataScope.None;
        }

        var rows = await repository.ListDataScopesAsync(userId, organizationId, cancellationToken);
        var units = await ExpandAsync(organizationId, rows, cancellationToken)
            ?? (await organizations.ListSubtreeNodesAsync(organizationId, cancellationToken)).Where(n => n.Active).ToList();
        return new EffectiveDataScope(
            true,
            !rows.Any(r => r.ScopeType == DataScopeTypes.Unit),
            units.Select(u => u.Id).Order().ToList(),
            rows.Any(r => r.ScopeType == DataScopeTypes.OwnRecords),
            rows.Any(r => r.ScopeType == DataScopeTypes.AssignedRecords),
            await HoldsSystemAdministratorAsync(userId, organizationId, cancellationToken));
    }

    private async Task<bool> HoldsSystemAdministratorAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        foreach (var assignment in await repository.ListUserRolesAsync(userId, organizationId, cancellationToken))
        {
            if (await repository.GetRoleAsync(assignment.RoleId, cancellationToken) is { GrantsAll: true, Active: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The allowed active units, or null when no Unit row restricts the organisation.</summary>
    public async Task<IReadOnlyList<OrganizationNode>?> ExpandAsync(Guid organizationId, IReadOnlyList<UserDataScope> rows, CancellationToken cancellationToken)
    {
        var unitRows = rows.Where(r => r.ScopeType == DataScopeTypes.Unit && r.UnitId is not null).ToList();
        if (unitRows.Count == 0)
        {
            return null;
        }

        var subtree = await organizations.ListSubtreeNodesAsync(organizationId, cancellationToken);
        var active = subtree.Where(n => n.Active).ToList();
        var allowed = new Dictionary<Guid, OrganizationNode>();
        foreach (var row in unitRows)
        {
            if (active.FirstOrDefault(n => n.Id == row.UnitId) is not { } unit)
            {
                continue;
            }

            foreach (var node in row.IncludeDescendants ? active.Where(n => n.Path.StartsWith(unit.Path, StringComparison.Ordinal)) : [unit])
            {
                allowed[node.Id] = node;
            }
        }

        return allowed.Values.OrderBy(n => n.Path, StringComparer.Ordinal).ToList();
    }
}

public static class GetUserDataScopesHandler
{
    public static async Task<UserDataScopesDto> Handle(GetUserDataScopes query, IAuthorizationRepository repository, IUserRepository users, IOrganizationLookup organizations, DataScopeService scopes, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(query.UserId, cancellationToken) ?? throw new NotFoundException("User", query.UserId);
        DataScopeRules.EnsureAssigned(user, query.OrganizationId);
        var rows = await repository.ListDataScopesAsync(user.Id, query.OrganizationId, cancellationToken);
        return await DataScopeRules.ToDtoAsync(user.Id, query.OrganizationId, rows, organizations, scopes, cancellationToken);
    }
}

public static class ReplaceUserDataScopesHandler
{
    public static async Task<UserDataScopesDto> Handle(
        ReplaceUserDataScopes command,
        IAuthorizationRepository repository,
        IUserRepository users,
        IOrganizationLookup organizations,
        DataScopeService scopes,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(command.UserId, cancellationToken) ?? throw new NotFoundException("User", command.UserId);
        DataScopeRules.EnsureNotSelf(user, currentUser);
        DataScopeRules.EnsureAssigned(user, command.OrganizationId);
        var current = await repository.ListDataScopesAsync(user.Id, command.OrganizationId, cancellationToken);
        var subtree = await organizations.ListSubtreeNodesAsync(command.OrganizationId, cancellationToken);
        var wanted = DataScopeRules.Build(user.Id, command.OrganizationId, command.Scopes, current, subtree);

        var before = DataScopeRules.Describe(current, subtree);
        var after = DataScopeRules.Describe(wanted, subtree);
        if (!before.SequenceEqual(after))
        {
            DataScopeRules.Apply(repository, current, wanted);
            await publisher.PublishAsync(new UserDataScopeChangedV1(user.Id, command.OrganizationId) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
            await audit.RecordAsync(DataScopeRules.Audit(user, command.OrganizationId, before, after), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await evictor.EvictAsync([(user.Id, command.OrganizationId)], cancellationToken);
        }

        var rows = await repository.ListDataScopesAsync(user.Id, command.OrganizationId, cancellationToken);
        return await DataScopeRules.ToDtoAsync(user.Id, command.OrganizationId, rows, organizations, scopes, cancellationToken);
    }
}

/// <summary>Rules of data-scope changes (DataAccessScopes.md §1.1).</summary>
public static class DataScopeRules
{
    /// <summary>Nobody changes their own scopes (409, like own roles).</summary>
    public static void EnsureNotSelf(User user, ICurrentUser currentUser)
    {
        if (string.Equals(currentUser.UserId, user.Id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("data_scope.self_assignment", "You cannot change your own data scope.");
        }
    }

    /// <summary>Scopes exist only for the user's assigned organisations.</summary>
    public static void EnsureAssigned(User user, Guid organizationId)
    {
        if (user.Organizations.All(o => o.OrganizationId != organizationId))
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("data_scope.organization_not_assigned", "organizationId", "The user is not assigned to this organisation.")]);
        }
    }

    /// <summary>
    /// Builds the wanted rows (duplicates collapsed). A unit must lie in the organisation's subtree and be active,
    /// unless the same row is already stored (an inactive unit may be kept, it is ignored in evaluation).
    /// </summary>
    public static List<UserDataScope> Build(Guid userId, Guid organizationId, IReadOnlyList<DataScopeEntryRequest> entries, IReadOnlyList<UserDataScope> current, IReadOnlyList<OrganizationNode> subtree)
    {
        var rows = new Dictionary<string, UserDataScope>(StringComparer.Ordinal);
        var violations = new List<RuleViolation>();
        foreach (var entry in entries)
        {
            var type = DataScopeTypes.Normalise(entry.ScopeType)!;
            var row = type == DataScopeTypes.Unit
                ? UserDataScope.ForUnit(userId, organizationId, entry.UnitId!.Value, entry.IncludeDescendants ?? true)
                : UserDataScope.ForRecords(userId, organizationId, type);
            if (type == DataScopeTypes.Unit && !IsAllowedUnit(row, current, subtree))
            {
                violations.Add(RuleViolations.Violation("data_scope.unit_invalid", "scopes", $"Unit '{entry.UnitId}' is not an active unit of this organisation."));
                continue;
            }

            rows.TryAdd(row.Key, row);
        }

        RuleViolations.ThrowIfAny(violations);
        return rows.Values.ToList();
    }

    /// <summary>
    /// Removes rows no longer wanted, updates the include-descendants flag of kept unit rows (same unique key, so no
    /// delete + insert of one key in a single save) and adds the new ones. Kept rows keep their id and audit fields.
    /// </summary>
    public static void Apply(IAuthorizationRepository repository, IReadOnlyList<UserDataScope> current, IReadOnlyList<UserDataScope> wanted)
    {
        foreach (var existing in current)
        {
            if (wanted.FirstOrDefault(w => w.Key == existing.Key) is { } kept)
            {
                existing.SetIncludeDescendants(kept.IncludeDescendants);
                continue;
            }

            repository.Remove(existing);
        }

        foreach (var added in wanted.Where(w => current.All(c => c.Key != w.Key)))
        {
            repository.Add(added);
        }
    }

    /// <summary>Readable, sorted description of rows for the audit trail, e.g. <c>Unit HQ (+ below)</c>, <c>OwnRecords</c>.</summary>
    public static List<string> Describe(IEnumerable<UserDataScope> rows, IReadOnlyList<OrganizationNode> subtree) =>
        rows.Select(r => r.UnitId is { } unitId
                ? $"Unit {subtree.FirstOrDefault(n => n.Id == unitId)?.Code ?? unitId.ToString()}{(r.IncludeDescendants ? " (+ below)" : string.Empty)}"
                : r.ScopeType)
            .Order(StringComparer.Ordinal)
            .ToList();

    public static AuditEntry Audit(User user, Guid organizationId, IReadOnlyList<string> before, IReadOnlyList<string> after) => new()
    {
        Category = AuditCategories.UserAdministration,
        Action = "admin.user.data-scope-changed",
        Summary = $"Data scope of '{user.Username}' changed.",
        EntityType = "User",
        EntityId = user.Id.ToString(),
        PreviousValues = new Dictionary<string, object?> { ["organizationId"] = organizationId, ["scopes"] = before },
        NewValues = new Dictionary<string, object?> { ["organizationId"] = organizationId, ["scopes"] = after },
    };

    public static async Task<UserDataScopesDto> ToDtoAsync(Guid userId, Guid organizationId, IReadOnlyList<UserDataScope> rows, IOrganizationLookup organizations, DataScopeService scopes, CancellationToken cancellationToken)
    {
        var subtree = await organizations.ListSubtreeNodesAsync(organizationId, cancellationToken);
        var entries = rows
            .Select(r => (Row: r, Unit: subtree.FirstOrDefault(n => n.Id == r.UnitId)))
            .OrderBy(x => x.Row.ScopeType, StringComparer.Ordinal).ThenBy(x => x.Unit?.Path, StringComparer.Ordinal)
            .Select(x => new DataScopeEntryDto(x.Row.ScopeType, x.Row.UnitId, x.Unit?.Code, x.Unit?.Name, x.Unit?.Active, x.Row.IncludeDescendants))
            .ToList();
        var units = await scopes.ExpandAsync(organizationId, rows, cancellationToken);
        var effective = new EffectiveDataScopeDto(
            units is null,
            units?.Select(u => new ScopeUnitDto(u.Id, u.Code, u.Name)).ToList() ?? [],
            rows.Any(r => r.ScopeType == DataScopeTypes.OwnRecords),
            rows.Any(r => r.ScopeType == DataScopeTypes.AssignedRecords));
        return new UserDataScopesDto(userId, organizationId, entries, effective);
    }

    private static bool IsAllowedUnit(UserDataScope row, IReadOnlyList<UserDataScope> current, IReadOnlyList<OrganizationNode> subtree) =>
        subtree.FirstOrDefault(n => n.Id == row.UnitId) is { } unit
        && (unit.Active || current.Any(c => c.UnitId == row.UnitId));
}

/// <summary>
/// Evicts cached data scopes when the unit tree of an organisation changes. A unit created, deactivated or reactivated
/// changes the expanded unit set of every user with Unit rows there, and the "all active units" list of every
/// whole-organisation user (used to check written units), so every user assigned to the organisation is evicted too.
/// </summary>
public sealed class DataScopeUnitEviction(IAuthorizationRepository repository, IPermissionCacheEvictor evictor)
{
    /// <summary>Call after the unit change is committed. <paramref name="unitPath"/> is the unit's <c>/id/…/id/</c> path.</summary>
    public async Task EvictForUnitAsync(string unitPath, CancellationToken cancellationToken)
    {
        var ancestors = unitPath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => Guid.TryParse(segment, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
        var holders = await repository.ListUnitTreeDependentsAsync(ancestors, cancellationToken);
        await evictor.EvictAsync(holders, cancellationToken);
    }
}
