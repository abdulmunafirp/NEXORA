using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>
/// Phase 3 C6 (Phase3_C6_Task_Plan.md E-C6-2, W6): the Trial Balance and General Ledger screens move from the Accounting
/// Engine (Accounts menu) to Reporting (Reports menu). Once – while a seeded item still points to its old route – every
/// role holding the old view key also gets the new one, so nobody loses the moved page, and the menu item is repointed.
/// Runs after start-up (outbox) and is audited like the matching API changes. Idempotent; a second run finds nothing.
/// </summary>
public sealed record MoveReportScreens;

/// <summary>One moved screen: menu code, old route / key, new route / key, new order under Reports.</summary>
public sealed record ReportScreenMove(string MenuCode, string OldRoute, string OldKey, string NewRoute, string NewKey, int SortOrder);

public static partial class MoveReportScreensHandler
{
    public const string ReportsMenuCode = "reports";

    public static readonly IReadOnlyList<ReportScreenMove> Moves =
    [
        new("accounts.trial-balance", "/accounts/trial-balance", "accounts.trial-balance.view", "/reports/trial-balance", "reports.statements.view", 10),
        new("accounts.ledger", "/accounts/ledger", "accounts.ledger.view", "/reports/general-ledger", "reports.ledger.view", 50),
    ];

    public static async Task<int> Handle(
        MoveReportScreens command, IAuthorizationRepository repository, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor, TimeProvider timeProvider, ILogger<MoveReportScreens> logger, CancellationToken cancellationToken)
    {
        var menu = await repository.ListMenuItemsAsync(cancellationToken);
        var reports = menu.FirstOrDefault(m => string.Equals(m.Code, ReportsMenuCode, StringComparison.OrdinalIgnoreCase));
        var pending = Moves.Select(m => (Move: m, Item: menu.FirstOrDefault(i => string.Equals(i.Code, m.MenuCode, StringComparison.OrdinalIgnoreCase))))
            .Where(p => p.Item is not null && p.Item.Route == p.Move.OldRoute).ToList();
        if (reports is null || pending.Count == 0)
        {
            return 0;
        }

        var holders = new List<UserRole>();
        foreach (var (move, item) in pending)
        {
            holders.AddRange(await GrantAsync(move, repository, publisher, audit, timeProvider, cancellationToken));
            var before = MenuRules.Snapshot(item!);
            item!.Update(reports.Id, new MenuItemDetails(item.Title, item.Icon, move.NewRoute, move.NewKey, move.SortOrder));
            await audit.RecordAsync(MenuRules.Audit("admin.menu.updated", $"Menu item {item.Code} moved to Reports ({move.NewRoute}, {move.NewKey}) with the Phase 3 reports.", item, before, MenuRules.Snapshot(item)), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync(AuthorizationRules.HolderEntries(holders), cancellationToken);
        LogMoved(logger, pending.Count);
        return pending.Count;
    }

    /// <summary>Adds <see cref="ReportScreenMove.NewKey"/> to every non-system role holding the old key; audited per role.</summary>
    private static async Task<IReadOnlyList<UserRole>> GrantAsync(
        ReportScreenMove move, IAuthorizationRepository repository, IIntegrationEventPublisher publisher, IAuditPublisher audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var keys = await repository.ListPermissionsByKeysAsync([move.OldKey, move.NewKey], cancellationToken);
        if (keys.FirstOrDefault(p => p.Key == move.OldKey) is not { } oldKey || keys.FirstOrDefault(p => p.Key == move.NewKey) is not { } newKey)
        {
            return [];
        }

        var holders = new List<UserRole>();
        foreach (var role in (await repository.ListRolesAsync(cancellationToken)).Where(r => !r.IsSystem && r.Permissions.Any(p => p.PermissionId == oldKey.Id) && r.Permissions.All(p => p.PermissionId != newKey.Id)))
        {
            role.ReplacePermissions([.. role.Permissions.Select(p => p.PermissionId), newKey.Id], timeProvider.GetUtcNow(), null);
            repository.Touch(role);
            var roleHolders = await repository.ListRoleHoldersAsync(role.Id, cancellationToken);
            holders.AddRange(roleHolders);
            await publisher.PublishAsync(new RolePermissionsChangedV1(role.Id, roleHolders.Select(h => h.UserId).Distinct().ToList()));
            await audit.RecordAsync(RoleMapping.Audit("admin.role.permissions-changed", $"Permissions of role {role.Code} changed (+1, -0): {move.NewKey} granted because the screen of {move.OldKey} moved to Reports.", role,
                new Dictionary<string, object?> { ["reason"] = "Phase 3 C6 report screen move" }, new Dictionary<string, object?> { ["added"] = new[] { move.NewKey } }), cancellationToken);
        }

        return holders;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} report screens moved to the Reports menu (Phase 3 C6); roles with the old view keys received the new ones.")]
    private static partial void LogMoved(ILogger logger, int count);
}
