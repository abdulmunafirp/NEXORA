import { lazy, type ComponentType, type LazyExoticComponent } from 'react';

/**
 * Central definition of every page of the application shell. The navigation itself comes from the server menu
 * (GET /api/v1/me/permissions, RolePermissionManagement.md §1.2), which may only point to routes listed in
 * app/routes.json. tests/frontend/Check-FrontendRules.ps1 fails when a route here is missing from routes.json or
 * declares a different permission.
 */
export interface AppRoute {
  readonly path: string;
  /** Page title shown in the header. */
  readonly label: string;
  readonly component: LazyExoticComponent<ComponentType>;
  /** Permission key required to open the page (same key as in routes.json); pages without one need a signed-in user only. */
  readonly requiredPermission?: string;
}

export const appRoutes: readonly AppRoute[] = [
  {
    path: '/',
    label: 'Overview',
    component: lazy(() => import('@/domains/dashboard/pages/OverviewPage')),
  },
  {
    path: '/administration/users',
    label: 'Users',
    component: lazy(() => import('@/domains/users/pages/UsersPage')),
    requiredPermission: 'admin.user.view',
  },
  {
    path: '/administration/organizations',
    label: 'Organisations',
    component: lazy(() => import('@/domains/organizations/pages/OrganizationsPage')),
    requiredPermission: 'admin.organization.view',
  },
  {
    path: '/administration/roles',
    label: 'Roles',
    component: lazy(() => import('@/domains/roles/pages/RolesPage')),
    requiredPermission: 'admin.role.view',
  },
  {
    path: '/administration/audit-log',
    label: 'Audit log',
    component: lazy(() => import('@/domains/audit/pages/AuditLogPage')),
    requiredPermission: 'audit.record.view',
  },
  {
    path: '/administration/settings',
    label: 'Settings',
    component: lazy(() => import('@/domains/settings/pages/SettingsPage')),
    requiredPermission: 'config.setting.view',
  },
  {
    path: '/administration/menu',
    label: 'Menu configuration',
    component: lazy(() => import('@/domains/menu/pages/MenuConfigurationPage')),
    requiredPermission: 'admin.menu.configure',
  },
  {
    path: '/administration/notification-templates',
    label: 'Notification templates',
    component: lazy(() => import('@/domains/notifications/pages/NotificationTemplatesPage')),
    requiredPermission: 'notification.template.view',
  },
  {
    path: '/administration/email-log',
    label: 'Email delivery log',
    component: lazy(() => import('@/domains/notifications/pages/EmailLogPage')),
    requiredPermission: 'notification.delivery.view',
  },
  {
    path: '/administration/party-migration',
    label: 'Party migration',
    component: lazy(() => import('@/domains/masters/pages/PartyMigrationPage')),
    requiredPermission: 'parties.migration.run',
  },
  {
    path: '/masters/customers',
    label: 'Customers',
    component: lazy(() => import('@/domains/masters/pages/CustomersPage')),
    requiredPermission: 'parties.customer.view',
  },
  {
    path: '/masters/suppliers',
    label: 'Suppliers and karigars',
    component: lazy(() => import('@/domains/masters/pages/SuppliersPage')),
    requiredPermission: 'parties.supplier.view',
  },
  {
    path: '/inventory/board-rates',
    label: 'Board rates',
    component: lazy(() => import('@/domains/inventory/pages/BoardRatesPage')),
    requiredPermission: 'inventory.rate.view',
  },
  {
    path: '/inventory/metals',
    label: 'Metals and purities',
    component: lazy(() => import('@/domains/inventory/pages/MetalsPage')),
    requiredPermission: 'inventory.master.view',
  },
  {
    path: '/inventory/categories',
    label: 'Item categories',
    component: lazy(() => import('@/domains/inventory/pages/CategoriesPage')),
    requiredPermission: 'inventory.master.view',
  },
  {
    path: '/inventory/designs',
    label: 'Designs',
    component: lazy(() => import('@/domains/inventory/pages/DesignsPage')),
    requiredPermission: 'inventory.master.view',
  },
  {
    path: '/inventory/locations',
    label: 'Warehouses and locations',
    component: lazy(() => import('@/domains/inventory/pages/LocationsPage')),
    requiredPermission: 'inventory.master.view',
  },
  {
    path: '/inventory/stock',
    label: 'Stock',
    component: lazy(() => import('@/domains/inventory/pages/StockPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/receipts',
    label: 'Opening stock',
    component: lazy(() => import('@/domains/inventory/pages/ReceiptsPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/taggings',
    label: 'Tagging',
    component: lazy(() => import('@/domains/inventory/pages/TaggingsPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/transfers',
    label: 'Transfers',
    component: lazy(() => import('@/domains/inventory/pages/TransfersPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/adjustments',
    label: 'Adjustments',
    component: lazy(() => import('@/domains/inventory/pages/AdjustmentsPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/melting',
    label: 'Melting',
    component: lazy(() => import('@/domains/inventory/pages/MeltingPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/inventory/counts',
    label: 'Stock counts',
    component: lazy(() => import('@/domains/inventory/pages/CountsPage')),
    requiredPermission: 'inventory.stock.view',
  },
  {
    path: '/purchasing/bills',
    label: 'Supplier bills',
    component: lazy(() => import('@/domains/purchasing/pages/SupplierBillsPage')),
    requiredPermission: 'purchasing.bill.view',
  },
  {
    path: '/purchasing/payments',
    label: 'Supplier payments',
    component: lazy(() => import('@/domains/purchasing/pages/SupplierPaymentsPage')),
    requiredPermission: 'purchasing.payment.view',
  },
  {
    path: '/purchasing/returns',
    label: 'Purchase returns',
    component: lazy(() => import('@/domains/purchasing/pages/PurchaseReturnsPage')),
    requiredPermission: 'purchasing.return.view',
  },
  {
    path: '/purchasing/job-work',
    label: 'Job work',
    component: lazy(() => import('@/domains/purchasing/pages/JobWorkPage')),
    requiredPermission: 'purchasing.jobwork.view',
  },
  {
    path: '/purchasing/karigar-metal',
    label: 'Karigar metal',
    component: lazy(() => import('@/domains/purchasing/pages/KarigarMetalPage')),
    requiredPermission: 'purchasing.metal.view',
  },
  {
    path: '/sales/orders',
    label: 'Sales orders',
    component: lazy(() => import('@/domains/sales/pages/OrdersPage')),
    requiredPermission: 'sales.order.view',
  },
  {
    path: '/sales/invoices',
    label: 'Sales invoices',
    component: lazy(() => import('@/domains/sales/pages/InvoicesPage')),
    requiredPermission: 'sales.invoice.view',
  },
  {
    path: '/sales/receipts',
    label: 'Receipts and refunds',
    component: lazy(() => import('@/domains/sales/pages/ReceiptsPage')),
    requiredPermission: 'sales.receipt.view',
  },
  {
    path: '/sales/returns',
    label: 'Sales returns',
    component: lazy(() => import('@/domains/sales/pages/ReturnsPage')),
    requiredPermission: 'sales.return.view',
  },
  {
    path: '/sales/old-gold',
    label: 'Old gold',
    component: lazy(() => import('@/domains/sales/pages/OldGoldPage')),
    requiredPermission: 'sales.oldgold.view',
  },
  {
    path: '/accounts/chart',
    label: 'Chart of accounts',
    component: lazy(() => import('@/domains/accounts/pages/ChartOfAccountsPage')),
    requiredPermission: 'accounts.coa.view',
  },
  {
    path: '/accounts/periods',
    label: 'Years and periods',
    component: lazy(() => import('@/domains/accounts/pages/FinancialPeriodsPage')),
    requiredPermission: 'accounts.year.view',
  },
  {
    path: '/accounts/journals',
    label: 'Journals',
    component: lazy(() => import('@/domains/accounts/pages/JournalsPage')),
    requiredPermission: 'accounts.journal.view',
  },
  {
    path: '/accounts/vouchers',
    label: 'Vouchers',
    component: lazy(() => import('@/domains/accounts/pages/VouchersPage')),
    requiredPermission: 'accounts.voucher.view',
  },
  {
    path: '/accounts/bank-accounts',
    label: 'Bank and cash accounts',
    component: lazy(() => import('@/domains/accounts/pages/BankAccountsPage')),
    requiredPermission: 'accounts.bank.view',
  },
  {
    path: '/accounts/bank-reconciliation',
    label: 'Bank reconciliation',
    component: lazy(() => import('@/domains/accounts/pages/BankReconciliationPage')),
    requiredPermission: 'accounts.bank.reconcile',
  },
  {
    path: '/accounts/tax-codes',
    label: 'Tax codes',
    component: lazy(() => import('@/domains/accounts/pages/TaxCodesPage')),
    requiredPermission: 'accounts.tax.view',
  },
  {
    path: '/accounts/tax-registrations',
    label: 'Tax registrations',
    component: lazy(() => import('@/domains/accounts/pages/TaxRegistrationsPage')),
    requiredPermission: 'accounts.tax.view',
  },
  {
    path: '/accounts/opening-balances',
    label: 'Opening balances',
    component: lazy(() => import('@/domains/accounts/pages/OpeningBalancesPage')),
    requiredPermission: 'accounts.opening.view',
  },
  {
    path: '/accounts/event-mappings',
    label: 'Accounting event mappings',
    component: lazy(() => import('@/domains/accounts/pages/EventMappingsPage')),
    requiredPermission: 'accounts.event.view',
  },
  {
    path: '/accounts/posting-exceptions',
    label: 'Posting exceptions',
    component: lazy(() => import('@/domains/accounts/pages/PostingExceptionsPage')),
    requiredPermission: 'accounts.posting-exception.view',
  },
  {
    path: '/reports/projections',
    label: 'Reporting data status',
    component: lazy(() => import('@/domains/reports/pages/ReportingStatusPage')),
    requiredPermission: 'reports.projection.view',
  },
  {
    path: '/reports/operational-reconciliation',
    label: 'Operational reconciliation',
    component: lazy(() => import('@/domains/reports/pages/OperationalReconciliationPage')),
    requiredPermission: 'reports.reconciliation.view',
  },
  {
    path: '/reports/sales-register',
    label: 'Sales register',
    component: lazy(() => import('@/domains/reports/pages/SalesRegisterPage')),
    requiredPermission: 'reports.sales.view',
  },
  {
    path: '/reports/purchase-register',
    label: 'Purchase register',
    component: lazy(() => import('@/domains/reports/pages/PurchaseRegisterPage')),
    requiredPermission: 'reports.purchases.view',
  },
  {
    path: '/reports/gst-summary',
    label: 'GST summary',
    component: lazy(() => import('@/domains/reports/pages/GstSummaryPage')),
    requiredPermission: 'reports.gst.view',
  },
  {
    path: '/reports/order-book',
    label: 'Order book',
    component: lazy(() => import('@/domains/reports/pages/OrderBookPage')),
    requiredPermission: 'reports.sales.view',
  },
  {
    path: '/reports/stock-summary',
    label: 'Stock summary',
    component: lazy(() => import('@/domains/reports/pages/StockSummaryPage')),
    requiredPermission: 'reports.stock.view',
  },
  {
    path: '/reports/stock-ledger',
    label: 'Stock ledger',
    component: lazy(() => import('@/domains/reports/pages/StockLedgerPage')),
    requiredPermission: 'reports.stock.view',
  },
  {
    path: '/reports/karigar-metal',
    label: 'Karigar metal balances',
    component: lazy(() => import('@/domains/reports/pages/KarigarMetalPage')),
    requiredPermission: 'reports.purchases.view',
  },
  {
    path: '/reports/board-rate-history',
    label: 'Board-rate history',
    component: lazy(() => import('@/domains/reports/pages/BoardRateHistoryPage')),
    requiredPermission: 'reports.stock.view',
  },
  {
    path: '/accounts/approvals',
    label: 'My approvals',
    component: lazy(() => import('@/domains/accounts/pages/ApprovalsPage')),
    requiredPermission: 'workflow.approval.view',
  },
  {
    path: '/accounts/approval-rules',
    label: 'Approval rules',
    component: lazy(() => import('@/domains/accounts/pages/ApprovalRulesPage')),
    requiredPermission: 'workflow.rule.view',
  },
  {
    path: '/reports/trial-balance',
    label: 'Trial balance',
    component: lazy(() => import('@/domains/reports/pages/TrialBalancePage')),
    requiredPermission: 'reports.statements.view',
  },
  {
    path: '/reports/profit-and-loss',
    label: 'Profit and loss',
    component: lazy(() => import('@/domains/reports/pages/ProfitAndLossPage')),
    requiredPermission: 'reports.statements.view',
  },
  {
    path: '/reports/balance-sheet',
    label: 'Balance sheet',
    component: lazy(() => import('@/domains/reports/pages/BalanceSheetPage')),
    requiredPermission: 'reports.statements.view',
  },
  {
    path: '/reports/cash-flow',
    label: 'Cash flow',
    component: lazy(() => import('@/domains/reports/pages/CashFlowPage')),
    requiredPermission: 'reports.statements.view',
  },
  {
    path: '/reports/general-ledger',
    label: 'General ledger',
    component: lazy(() => import('@/domains/reports/pages/GeneralLedgerPage')),
    requiredPermission: 'reports.ledger.view',
  },
  {
    path: '/reports/account-ledger',
    label: 'Account ledger',
    component: lazy(() => import('@/domains/reports/pages/AccountLedgerPage')),
    requiredPermission: 'reports.ledger.view',
  },
  {
    path: '/reports/journal-register',
    label: 'Journal register',
    component: lazy(() => import('@/domains/reports/pages/JournalRegisterPage')),
    requiredPermission: 'reports.registers.view',
  },
  {
    path: '/reports/voucher-register',
    label: 'Voucher register',
    component: lazy(() => import('@/domains/reports/pages/VoucherRegisterPage')),
    requiredPermission: 'reports.registers.view',
  },
  {
    path: '/reports/transaction-summary',
    label: 'Transaction summary',
    component: lazy(() => import('@/domains/reports/pages/TransactionSummaryPage')),
    requiredPermission: 'reports.registers.view',
  },
  {
    path: '/reports/receivable-ageing',
    label: 'Receivable ageing',
    component: lazy(() => import('@/domains/reports/pages/ReceivableAgeingPage')),
    requiredPermission: 'reports.receivables.view',
  },
  {
    path: '/reports/payable-ageing',
    label: 'Payable ageing',
    component: lazy(() => import('@/domains/reports/pages/PayableAgeingPage')),
    requiredPermission: 'reports.payables.view',
  },
  {
    path: '/reports/customer-statement',
    label: 'Customer statement',
    component: lazy(() => import('@/domains/reports/pages/CustomerStatementPage')),
    requiredPermission: 'reports.receivables.view',
  },
  {
    path: '/reports/supplier-statement',
    label: 'Supplier statement',
    component: lazy(() => import('@/domains/reports/pages/SupplierStatementPage')),
    requiredPermission: 'reports.payables.view',
  },
  {
    path: '/reports/layouts',
    label: 'Statement layouts',
    component: lazy(() => import('@/domains/reports/pages/StatementLayoutsPage')),
    requiredPermission: 'reports.layout.view',
  },
  {
    path: '/profile',
    label: 'My profile',
    component: lazy(() => import('@/domains/profile/pages/ProfilePage')),
  },
  {
    path: '/notifications',
    label: 'Notifications',
    component: lazy(() => import('@/domains/notifications/pages/NotificationsPage')),
  },
  {
    path: '/access-denied',
    label: 'Access denied',
    component: lazy(() => import('@/shared/pages/AccessDeniedPage')),
  },
];

/** Shell pages that are not navigation targets and therefore not in routes.json (the profile and the notifications are opened from the user menu / header bell). */
export const shellOnlyRoutes: readonly string[] = ['/profile', '/notifications', '/access-denied'];

export function findRouteByPath(pathname: string): AppRoute | undefined {
  return appRoutes.find((route) => route.path === pathname);
}

/** True when this frontend build implements the route (menu items for other routes are not shown). */
export function isImplementedRoute(path: string): boolean {
  return appRoutes.some((route) => route.path === path);
}
