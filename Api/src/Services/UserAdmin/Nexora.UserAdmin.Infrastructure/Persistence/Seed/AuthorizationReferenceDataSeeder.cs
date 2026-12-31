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

        // Phase 4 C1 (PartyMaster.md, E-C1-5). Keys belong to the Party service; items stay hidden until it has registered them.
        // The Phase 2B item accounts.parties is no longer seeded; on an existing database MovePartyMaster deactivates it once.
        ("administration.party-migration", "administration", "Party migration", "SwapOutlined", "/administration/party-migration", "parties.migration.run", 90),
        ("masters", null, "Masters", "TeamOutlined", null, null, 45),
        ("masters.customers", "masters", "Customers", "ContactsOutlined", "/masters/customers", "parties.customer.view", 10),
        ("masters.suppliers", "masters", "Suppliers", "ShopOutlined", "/masters/suppliers", "parties.supplier.view", 20),

        // Phase 4 C3 (E-C3-5, V11). Keys belong to Inventory; items stay hidden until it has registered them. No role carry-over (V15).
        ("inventory", null, "Inventory", "GoldOutlined", null, null, 47),
        ("inventory.board-rates", "inventory", "Board rates", "LineChartOutlined", "/inventory/board-rates", "inventory.rate.view", 10),
        ("inventory.metals", "inventory", "Metals and purities", "ExperimentOutlined", "/inventory/metals", "inventory.master.view", 20),
        ("inventory.categories", "inventory", "Item categories", "AppstoreOutlined", "/inventory/categories", "inventory.master.view", 30),
        ("inventory.designs", "inventory", "Designs", "PictureOutlined", "/inventory/designs", "inventory.master.view", 40),
        ("inventory.locations", "inventory", "Warehouses and locations", "EnvironmentOutlined", "/inventory/locations", "inventory.master.view", 50),

        // Phase 4 C4 (E-C4-8): stock screens; each document screen is read with inventory.stock.view, its actions need their own keys.
        ("inventory.stock", "inventory", "Stock", "InboxOutlined", "/inventory/stock", "inventory.stock.view", 60),
        ("inventory.receipts", "inventory", "Opening stock", "ImportOutlined", "/inventory/receipts", "inventory.stock.view", 70),
        ("inventory.taggings", "inventory", "Tagging", "TagsOutlined", "/inventory/taggings", "inventory.stock.view", 80),
        ("inventory.transfers", "inventory", "Transfers", "SwapOutlined", "/inventory/transfers", "inventory.stock.view", 90),
        ("inventory.adjustments", "inventory", "Adjustments", "DiffOutlined", "/inventory/adjustments", "inventory.stock.view", 100),
        ("inventory.melting", "inventory", "Melting", "FireOutlined", "/inventory/melting", "inventory.stock.view", 110),
        ("inventory.counts", "inventory", "Stock counts", "ScanOutlined", "/inventory/counts", "inventory.stock.view", 120),

        // Phase 4 C5 (E-C5-8). Keys belong to Purchasing; items stay hidden until it has registered them. No role carry-over (Y20).
        ("purchasing", null, "Purchasing", "ShoppingCartOutlined", null, null, 48),
        ("purchasing.bills", "purchasing", "Supplier bills", "FileTextOutlined", "/purchasing/bills", "purchasing.bill.view", 10),
        ("purchasing.payments", "purchasing", "Supplier payments", "WalletOutlined", "/purchasing/payments", "purchasing.payment.view", 20),
        ("purchasing.returns", "purchasing", "Purchase returns", "RollbackOutlined", "/purchasing/returns", "purchasing.return.view", 30),
        ("purchasing.job-work", "purchasing", "Job work", "ToolOutlined", "/purchasing/job-work", "purchasing.jobwork.view", 40),
        ("purchasing.karigar-metal", "purchasing", "Karigar metal", "GoldOutlined", "/purchasing/karigar-metal", "purchasing.metal.view", 50),

        // Phase 4 C8a (L27). Keys belong to the Sales service; items stay hidden until it has registered them.
        ("sales", null, "Sales", "ShopOutlined", null, null, 49),
        ("sales.orders", "sales", "Orders", "SolutionOutlined", "/sales/orders", "sales.order.view", 10),
        ("sales.invoices", "sales", "Invoices", "FileDoneOutlined", "/sales/invoices", "sales.invoice.view", 20),
        ("sales.receipts", "sales", "Receipts", "WalletOutlined", "/sales/receipts", "sales.receipt.view", 30),
        ("sales.returns", "sales", "Returns", "RollbackOutlined", "/sales/returns", "sales.return.view", 40),
        ("sales.old-gold", "sales", "Old gold", "GoldOutlined", "/sales/old-gold", "sales.oldgold.view", 50),

        // Phase 2A (Sprint 6 C4). Keys belong to Accounting Configuration; items stay hidden until it has registered them.
        ("accounts", null, "Accounts", "AccountBookOutlined", null, null, 50),
        ("accounts.chart", "accounts", "Chart of accounts", "BookOutlined", "/accounts/chart", "accounts.coa.view", 10),
        ("accounts.periods", "accounts", "Years and periods", "CalendarOutlined", "/accounts/periods", "accounts.year.view", 20),
        ("accounts.journals", "accounts", "Journals", "FileTextOutlined", "/accounts/journals", "accounts.journal.view", 30),

        // Phase 2B (Sprint 10 C3). Keys belong to the Accounting Engine.
        ("accounts.vouchers", "accounts", "Vouchers", "WalletOutlined", "/accounts/vouchers", "accounts.voucher.view", 32),
        ("accounts.bank-accounts", "accounts", "Bank and cash accounts", "BankOutlined", "/accounts/bank-accounts", "accounts.bank.view", 36),
        ("accounts.bank-reconciliation", "accounts", "Bank reconciliation", "ReconciliationOutlined", "/accounts/bank-reconciliation", "accounts.bank.reconcile", 38),
        ("accounts.opening-balances", "accounts", "Opening balances", "FlagOutlined", "/accounts/opening-balances", "accounts.opening.view", 39),
        ("accounts.approvals", "accounts", "My approvals", "CheckSquareOutlined", "/accounts/approvals", "workflow.approval.view", 40),
        ("accounts.approval-rules", "accounts", "Approval rules", "BranchesOutlined", "/accounts/approval-rules", "workflow.rule.view", 50),

        // Phase 2B (Sprint 12). Event mappings belong to Accounting Configuration.
        ("accounts.event-mappings", "accounts", "Accounting event mappings", "ApiOutlined", "/accounts/event-mappings", "accounts.event.view", 80),
        ("accounts.posting-exceptions", "accounts", "Posting exceptions", "ExceptionOutlined", "/accounts/posting-exceptions", "accounts.posting-exception.view", 85),

        // Phase 4 (C2, TaxConfiguration.md §1.6). Tax configuration belongs to Accounting Configuration.
        ("accounts.tax-codes", "accounts", "Tax codes", "PercentageOutlined", "/accounts/tax-codes", "accounts.tax.view", 90),
        ("accounts.tax-registrations", "accounts", "Tax registrations", "SafetyCertificateOutlined", "/accounts/tax-registrations", "accounts.tax.view", 92),

        // Phase 3 (C2). The Reports group; its first screen belongs to the Reporting service (hidden until it has registered the key).
        ("reports", null, "Reports", "BarChartOutlined", null, null, 60),
        ("reports.projections", "reports", "Reporting data status", "DatabaseOutlined", "/reports/projections", "reports.projection.view", 90),

        // Phase 4 (C11b, E-C11-9). Operational reconciliation of the Reporting service, after Reporting data status.
        ("reports.operational-reconciliation", "reports", "Operational reconciliation", "ReconciliationOutlined", "/reports/operational-reconciliation", "reports.reconciliation.view", 95),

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

        // Phase 4 (C12a, E-C12-8). Operational reports of the Reporting service (projected Sales / Purchasing documents and orders).
        ("reports.sales-register", "reports", "Sales register", "ShoppingCartOutlined", "/reports/sales-register", "reports.sales.view", 100),
        ("reports.purchase-register", "reports", "Purchase register", "ShopOutlined", "/reports/purchase-register", "reports.purchases.view", 110),
        ("reports.gst-summary", "reports", "GST summary", "PercentageOutlined", "/reports/gst-summary", "reports.gst.view", 120),
        ("reports.order-book", "reports", "Order book", "CalendarOutlined", "/reports/order-book", "reports.sales.view", 130),

        // Phase 4 (C12b, E-C12-8). Stock, karigar metal and board-rate reports (projected Inventory / Purchasing records).
        ("reports.stock-summary", "reports", "Stock summary", "GoldOutlined", "/reports/stock-summary", "reports.stock.view", 140),
        ("reports.stock-ledger", "reports", "Stock ledger", "SwapOutlined", "/reports/stock-ledger", "reports.stock.view", 150),
        ("reports.karigar-metal", "reports", "Karigar metal balances", "TeamOutlined", "/reports/karigar-metal", "reports.purchases.view", 160),
        ("reports.board-rate-history", "reports", "Board-rate history", "LineChartOutlined", "/reports/board-rate-history", "reports.stock.view", 170),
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
        ("accounts.tax.view", "nexora-acctcfg"),
        ("inventory.master.view", "nexora-inventory"),
        ("inventory.rate.view", "nexora-inventory"),
        ("inventory.stock.view", "nexora-inventory"),
        ("purchasing.bill.view", "nexora-purchasing"),
        ("purchasing.payment.view", "nexora-purchasing"),
        ("purchasing.return.view", "nexora-purchasing"),
        ("purchasing.jobwork.view", "nexora-purchasing"),
        ("purchasing.metal.view", "nexora-purchasing"),
        ("sales.order.view", "nexora-sales"),
        ("sales.invoice.view", "nexora-sales"),
        ("sales.receipt.view", "nexora-sales"),
        ("sales.return.view", "nexora-sales"),
        ("sales.oldgold.view", "nexora-sales"),
        ("reports.projection.view", "nexora-reporting"),
        ("reports.statements.view", "nexora-reporting"),
        ("reports.ledger.view", "nexora-reporting"),
        ("reports.layout.view", "nexora-reporting"),
        ("reports.registers.view", "nexora-reporting"),
        ("reports.receivables.view", "nexora-reporting"),
        ("reports.payables.view", "nexora-reporting"),
        ("reports.reconciliation.view", "nexora-reporting"),
        ("reports.sales.view", "nexora-reporting"),
        ("reports.purchases.view", "nexora-reporting"),
        ("reports.gst.view", "nexora-reporting"),
        ("reports.stock.view", "nexora-reporting"),
        ("notification.template.view", "nexora-notification"),
        ("notification.delivery.view", "nexora-notification"),
        ("accounts.party.create", "nexora-engine"),
        ("accounts.party.edit", "nexora-engine"),
        ("accounts.party.deactivate", "nexora-engine"),
        ("accounts.party.export", "nexora-engine"),
        ("parties.migration.run", "nexora-party"),
        ("parties.customer.view", "nexora-party"),
        ("parties.customer.create", "nexora-party"),
        ("parties.customer.edit", "nexora-party"),
        ("parties.customer.deactivate", "nexora-party"),
        ("parties.customer.export", "nexora-party"),
        ("parties.supplier.view", "nexora-party"),
        ("parties.supplier.create", "nexora-party"),
        ("parties.supplier.edit", "nexora-party"),
        ("parties.supplier.deactivate", "nexora-party"),
        ("parties.supplier.export", "nexora-party"),
        ("parties.taxid.reveal", "nexora-party"),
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
