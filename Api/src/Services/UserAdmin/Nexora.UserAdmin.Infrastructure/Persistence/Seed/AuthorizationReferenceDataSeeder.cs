using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Infrastructure.Persistence.Seed;

/// <summary>
/// Authorization reference data for every environment (RolePermissionManagement.md §1.2, §1.3): User Administration's
/// own permission keys (so the seeded menu can reference them before the first catalogue registration), the protected
/// System Administrator role and the navigation tree for the screens that exist. Idempotent: only missing codes and
/// keys are added; rows edited by administrators are never changed. Not audited (reference data).
/// </summary>
internal sealed class AuthorizationReferenceDataSeeder(TimeProvider timeProvider) : IDataSeeder<UserAdminDbContext>
{
    /// <summary>Seeded menu: code, parent code, title, icon, route, permission, order.</summary>
    private static readonly (string Code, string? Parent, string Title, string? Icon, string? Route, string? Permission, int Order)[] Menu =
    [
        ("overview", null, "Overview", "DashboardOutlined", "/", null, 10),
        ("administration", null, "Administration", "SettingOutlined", null, null, 100),
        ("administration.organizations", "administration", "Organisations", "ApartmentOutlined", "/administration/organizations", OrganizationPermissionKeys.View, 10),
        ("administration.users", "administration", "Users", "TeamOutlined", "/administration/users", "admin.user.view", 20),
        ("administration.roles", "administration", "Roles", "SafetyCertificateOutlined", "/administration/roles", AuthorizationPermissions.ViewRoles, 30),

        // Sprint 5 screens. The permissions belong to Audit and Configuration; an item stays hidden until its owner
        // has registered the key and the user holds it.
        ("administration.audit-log", "administration", "Audit log", "AuditOutlined", "/administration/audit-log", "audit.record.view", 40),
        ("administration.settings", "administration", "Settings", "ControlOutlined", "/administration/settings", "config.setting.view", 50),
        ("administration.menu", "administration", "Menu configuration", "MenuOutlined", "/administration/menu", AuthorizationPermissions.ConfigureMenu, 60),

        // Phase 3 C7 (Notifications.md §3). Keys belong to the Notification service; items stay hidden until it has registered them.
        ("administration.notification-templates", "administration", "Notification templates", "NotificationOutlined", "/administration/notification-templates", "notification.template.view", 70),
        ("administration.email-log", "administration", "Email delivery log", "MailOutlined", "/administration/email-log", "notification.delivery.view", 80),

        // Phase 2A (Sprint 6 C4). Keys belong to Accounting Configuration; items stay hidden until it has registered them.
        ("accounts", null, "Accounts", "AccountBookOutlined", null, null, 50),
        ("accounts.chart", "accounts", "Chart of accounts", "BookOutlined", "/accounts/chart", "accounts.coa.view", 10),
        ("accounts.periods", "accounts", "Years and periods", "CalendarOutlined", "/accounts/periods", "accounts.year.view", 20),
        ("accounts.journals", "accounts", "Journals", "FileTextOutlined", "/accounts/journals", "accounts.journal.view", 30),

        // Phase 2B (Sprint 10 C3). Keys belong to the Accounting Engine.
        ("accounts.vouchers", "accounts", "Vouchers", "WalletOutlined", "/accounts/vouchers", "accounts.voucher.view", 32),
        ("accounts.parties", "accounts", "Customers and suppliers", "ContactsOutlined", "/accounts/parties", "accounts.party.view", 34),
        ("accounts.bank-accounts", "accounts", "Bank and cash accounts", "BankOutlined", "/accounts/bank-accounts", "accounts.bank.view", 36),
        ("accounts.bank-reconciliation", "accounts", "Bank reconciliation", "ReconciliationOutlined", "/accounts/bank-reconciliation", "accounts.bank.reconcile", 38),
        ("accounts.opening-balances", "accounts", "Opening balances", "FlagOutlined", "/accounts/opening-balances", "accounts.opening.view", 39),
        ("accounts.approvals", "accounts", "My approvals", "CheckSquareOutlined", "/accounts/approvals", "workflow.approval.view", 40),
        ("accounts.approval-rules", "accounts", "Approval rules", "BranchesOutlined", "/accounts/approval-rules", "workflow.rule.view", 50),

        // Phase 2B (Sprint 12). Event mappings belong to Accounting Configuration.
        ("accounts.event-mappings", "accounts", "Accounting event mappings", "ApiOutlined", "/accounts/event-mappings", "accounts.event.view", 80),
        ("accounts.posting-exceptions", "accounts", "Posting exceptions", "ExceptionOutlined", "/accounts/posting-exceptions", "accounts.posting-exception.view", 85),

        // Phase 3 (C2). The Reports group; its first screen belongs to the Reporting service (hidden until it has registered the key).
        ("reports", null, "Reports", "BarChartOutlined", null, null, 60),
        ("reports.projections", "reports", "Reporting data status", "DatabaseOutlined", "/reports/projections", "reports.projection.view", 90),

        // Phase 3 (C6, E-C6-2). Report screens of the Reporting service. The Trial Balance and General Ledger keep their
        // menu codes from Phase 2B: on an existing database MoveReportScreens repoints them (and grants the new keys) once.
        ("accounts.trial-balance", "reports", "Trial balance", "TableOutlined", "/reports/trial-balance", "reports.statements.view", 10),
        ("reports.profit-and-loss", "reports", "Profit and loss", "BarChartOutlined", "/reports/profit-and-loss", "reports.statements.view", 20),
        ("reports.balance-sheet", "reports", "Balance sheet", "AccountBookOutlined", "/reports/balance-sheet", "reports.statements.view", 30),
        ("reports.cash-flow", "reports", "Cash flow", "BankOutlined", "/reports/cash-flow", "reports.statements.view", 40),
        ("accounts.ledger", "reports", "General ledger", "ReadOutlined", "/reports/general-ledger", "reports.ledger.view", 50),
        ("reports.account-ledger", "reports", "Account ledger", "FileTextOutlined", "/reports/account-ledger", "reports.ledger.view", 60),
        ("reports.layouts", "reports", "Statement layouts", "AppstoreOutlined", "/reports/layouts", "reports.layout.view", 80),

        // Phase 3 (C6b). Register and sub-ledger screens; the party statement has one screen per ledger (one permission per route).
        ("reports.journal-register", "reports", "Journal register", "FileTextOutlined", "/reports/journal-register", "reports.registers.view", 62),
        ("reports.voucher-register", "reports", "Voucher register", "WalletOutlined", "/reports/voucher-register", "reports.registers.view", 64),
        ("reports.transaction-summary", "reports", "Transaction summary", "TableOutlined", "/reports/transaction-summary", "reports.registers.view", 66),
        ("reports.receivable-ageing", "reports", "Receivable ageing", "CalendarOutlined", "/reports/receivable-ageing", "reports.receivables.view", 70),
        ("reports.payable-ageing", "reports", "Payable ageing", "CalendarOutlined", "/reports/payable-ageing", "reports.payables.view", 72),
        ("reports.customer-statement", "reports", "Customer statement", "ContactsOutlined", "/reports/customer-statement", "reports.receivables.view", 74),
        ("reports.supplier-statement", "reports", "Supplier statement", "ContactsOutlined", "/reports/supplier-statement", "reports.payables.view", 76),
    ];

    /// <summary>
    /// Menu permissions owned by other services, with their owner. <c>menu_items.permission_key</c> references
    /// <c>permissions</c>, so a key its owner has not registered yet is added as an <b>inactive placeholder</b> under that
    /// owner: the item stays hidden, and the owner's first catalogue registration activates the key (same owner →
    /// refresh). Without it the seed fails on a database where the owner has not started yet.
    /// </summary>
    private static readonly (string Key, string Owner)[] ForeignMenuPermissions =
    [
        ("audit.record.view", "nexora-audit"),
        ("config.setting.view", "nexora-config"),
        ("accounts.coa.view", "nexora-acctcfg"),
        ("accounts.year.view", "nexora-acctcfg"),
        ("accounts.journal.view", "nexora-engine"),
        ("workflow.approval.view", "nexora-workflow"),
        ("workflow.rule.view", "nexora-workflow"),
        ("accounts.ledger.view", "nexora-engine"),
        ("accounts.trial-balance.view", "nexora-engine"),
        ("accounts.voucher.view", "nexora-engine"),
        ("accounts.party.view", "nexora-engine"),
        ("accounts.bank.view", "nexora-engine"),
        ("accounts.bank.reconcile", "nexora-engine"),
        ("accounts.opening.view", "nexora-engine"),
        ("accounts.event.view", "nexora-acctcfg"),
        ("accounts.posting-exception.view", "nexora-engine"),
        ("reports.projection.view", "nexora-reporting"),
        ("reports.statements.view", "nexora-reporting"),
        ("reports.ledger.view", "nexora-reporting"),
        ("reports.layout.view", "nexora-reporting"),
        ("reports.registers.view", "nexora-reporting"),
        ("reports.receivables.view", "nexora-reporting"),
        ("reports.payables.view", "nexora-reporting"),
        ("notification.template.view", "nexora-notification"),
        ("notification.delivery.view", "nexora-notification"),
    ];

    public int Order => 2;

    public async Task SeedAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        await SeedOwnPermissionsAsync(context, cancellationToken);
        if (!await context.Roles.AnyAsync(r => r.Code.ToLower() == Role.SystemAdministratorCode.ToLowerInvariant(), cancellationToken))
        {
            context.Roles.Add(Role.SystemAdministrator());
            await context.SaveChangesAsync(cancellationToken);
        }

        await SeedMenuAsync(context, cancellationToken);
    }

    private async Task SeedOwnPermissionsAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        var existing = (await context.Permissions.Select(p => p.Key).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var declaration in UserAdminPermissionCatalog.All.Where(d => !existing.Contains(d.Key)))
        {
            context.Permissions.Add(Permission.Register(declaration.Key, declaration.Description, UserAdminPermissionCatalog.ServiceName, timeProvider.GetUtcNow()));
        }

        foreach (var (key, owner) in ForeignMenuPermissions.Where(p => !existing.Contains(p.Key)))
        {
            var placeholder = Permission.Register(key, $"Waiting for the catalogue of {owner}.", owner, timeProvider.GetUtcNow());
            placeholder.Retire();
            context.Permissions.Add(placeholder);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedMenuAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        var items = await context.MenuItems.ToDictionaryAsync(m => m.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var (code, parent, title, icon, route, permission, order) in Menu.Where(m => !items.ContainsKey(m.Code)))
        {
            Guid? parentId = parent is not null && items.TryGetValue(parent, out var parentItem) ? parentItem.Id : null;
            var item = MenuItem.Create(parentId, code, new MenuItemDetails(title, icon, route, permission, order));
            context.MenuItems.Add(item);
            items[code] = item;
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Keys of the organisation module used by the menu (kept here to avoid a module dependency in the seed list).</summary>
    private static class OrganizationPermissionKeys
    {
        public const string View = "admin.organization.view";
    }
}
