using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>
/// Phase 4 C1 (Phase4_C1_Task_Plan.md E-C1-5, K9): customers and suppliers move from the Accounting Engine screen
/// (<c>/accounts/parties</c>, keys <c>accounts.party.*</c>) to the Party service's Masters screens (<c>parties.customer.*</c>,
/// <c>parties.supplier.*</c>). Once – while the seeded Phase 2B menu item is still active on its old route – every role holding
/// an old key also gets the new keys of the same action, <c>accounts.party.edit</c> also gives <c>parties.taxid.reveal</c>
/// (Phase 2B editors saw the full tax id), and the old menu item is deactivated. Runs after start-up and is audited like the
/// matching API changes. Idempotent; a second run finds nothing.
/// </summary>
public sealed record MovePartyMaster;

public static partial class MovePartyMasterHandler
{
    public const string OldMenuCode = "accounts.parties";
    public const string OldRoute = "/accounts/parties";

    /// <summary>Old Engine key → the Party service keys a role holding it receives.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> CarryOver = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["accounts.party.view"] = ["parties.customer.view", "parties.supplier.view"],
        ["accounts.party.create"] = ["parties.customer.create", "parties.supplier.create"],
        ["accounts.party.edit"] = ["parties.customer.edit", "parties.supplier.edit", "parties.taxid.reveal"],
        ["accounts.party.deactivate"] = ["parties.customer.deactivate", "parties.supplier.deactivate"],
        ["accounts.party.export"] = ["parties.customer.export", "parties.supplier.export"],
    };

    /// <summary>Every key the carry-over grants (seeded as inactive placeholders of the Party service when it has not registered yet).</summary>
    public static IReadOnlyList<string> NewKeys { get; } = CarryOver.Values.SelectMany(k => k).Distinct(StringComparer.Ordinal).ToList();

    public static async Task<int> Handle(
        MovePartyMaster command, IAuthorizationRepository repository, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor, TimeProvider timeProvider, ILogger<MovePartyMaster> logger, CancellationToken cancellationToken)
    {
        var item = (await repository.ListMenuItemsAsync(cancellationToken))
            .FirstOrDefault(i => string.Equals(i.Code, OldMenuCode, StringComparison.OrdinalIgnoreCase) && i.Active && i.Route == OldRoute);
        if (item is null)
        {
            return 0;
        }

        var keys = (await repository.ListPermissionsByKeysAsync([.. CarryOver.Keys, .. NewKeys], cancellationToken)).ToDictionary(p => p.Key, StringComparer.Ordinal);
        if (NewKeys.Any(k => !keys.ContainsKey(k)))
        {
            LogKeysMissing(logger);
            return 0;
        }

        var holders = new List<UserRole>();
        var changedRoles = 0;
        foreach (var role in (await repository.ListRolesAsync(cancellationToken)).Where(r => !r.IsSystem))
        {
            var held = role.Permissions.Select(p => p.PermissionId).ToHashSet();
            var added = CarryOver.Where(c => keys.TryGetValue(c.Key, out var old) && held.Contains(old.Id))
                .SelectMany(c => c.Value).Distinct(StringComparer.Ordinal)
                .Where(k => !held.Contains(keys[k].Id)).ToList();
            if (added.Count == 0)
            {
                continue;
            }

            role.ReplacePermissions([.. held, .. added.Select(k => keys[k].Id)], timeProvider.GetUtcNow(), null);
            repository.Touch(role);
            var roleHolders = await repository.ListRoleHoldersAsync(role.Id, cancellationToken);
            holders.AddRange(roleHolders);
            changedRoles++;
            await publisher.PublishAsync(new RolePermissionsChangedV1(role.Id, roleHolders.Select(h => h.UserId).Distinct().ToList()));
            await audit.RecordAsync(RoleMapping.Audit("admin.role.permissions-changed",
                $"Permissions of role {role.Code} changed (+{added.Count}, -0): the customer and supplier master moved to the Party service (Masters).", role,
                new Dictionary<string, object?> { ["reason"] = "Phase 4 C1 party master move" }, new Dictionary<string, object?> { ["added"] = added.ToArray() }), cancellationToken);
        }

        var before = MenuRules.Snapshot(item);
        item.Deactivate();
        await audit.RecordAsync(MenuRules.Audit("admin.menu.updated", $"Menu item {item.Code} deactivated: customers and suppliers moved to Masters.", item, before, MenuRules.Snapshot(item)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync(AuthorizationRules.HolderEntries(holders), cancellationToken);
        LogMoved(logger, changedRoles);
        return changedRoles;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Customers and suppliers moved to Masters (Phase 4 C1): {Count} roles received the Party service keys; the Phase 2B menu item was deactivated.")]
    private static partial void LogMoved(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party master move postponed: the Party service keys are not in the permission table yet.")]
    private static partial void LogKeysMissing(ILogger logger);
}
