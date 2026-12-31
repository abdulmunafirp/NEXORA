/**
 * Layout-only grouping of the existing menu pages (docs/UI/requirement.md §2.E, §3). The server menu stays the source of
 * the modules, their pages, titles, order and permissions; this file only says which pages of a module sit together in
 * one group of the sidebar – and therefore in one row of workspace tabs. Pages not listed here are shown in a
 * group named after their module, so a new menu item is never lost.
 */
export interface MenuGroupDefinition {
  readonly title: string;
  /** Name in MENU_ICONS. */
  readonly icon: string;
  readonly routes: readonly string[];
}

export const MENU_GROUPS: readonly MenuGroupDefinition[] = [
  { title: 'Business Partner', icon: 'TeamOutlined', routes: ['/masters/customers', '/masters/suppliers'] },

  { title: 'Rates and Masters', icon: 'LineChartOutlined', routes: ['/inventory/board-rates', '/inventory/metals', '/inventory/categories', '/inventory/designs', '/inventory/locations'] },
  { title: 'Stock', icon: 'InboxOutlined', routes: ['/inventory/stock', '/inventory/receipts', '/inventory/taggings'] },
  { title: 'Stock Movements', icon: 'SwapOutlined', routes: ['/inventory/transfers', '/inventory/adjustments', '/inventory/melting', '/inventory/counts'] },

  { title: 'Bills and Payments', icon: 'FileTextOutlined', routes: ['/purchasing/bills', '/purchasing/payments', '/purchasing/returns'] },
  { title: 'Karigar Work', icon: 'GoldOutlined', routes: ['/purchasing/job-work', '/purchasing/karigar-metal'] },

  { title: 'Orders and Invoices', icon: 'FileDoneOutlined', routes: ['/sales/orders', '/sales/invoices', '/sales/returns'] },
  { title: 'Receipts and Old Gold', icon: 'WalletOutlined', routes: ['/sales/receipts', '/sales/old-gold'] },

  { title: 'Ledger Setup', icon: 'BookOutlined', routes: ['/accounts/chart', '/accounts/periods', '/accounts/opening-balances'] },
  { title: 'Transactions', icon: 'FileTextOutlined', routes: ['/accounts/journals', '/accounts/vouchers'] },
  { title: 'Banking', icon: 'BankOutlined', routes: ['/accounts/bank-accounts', '/accounts/bank-reconciliation'] },
  { title: 'Approvals', icon: 'CheckSquareOutlined', routes: ['/accounts/approvals', '/accounts/approval-rules'] },
  { title: 'Event Posting', icon: 'ApiOutlined', routes: ['/accounts/event-mappings', '/accounts/posting-exceptions'] },
  { title: 'Tax', icon: 'PercentageOutlined', routes: ['/accounts/tax-codes', '/accounts/tax-registrations'] },

  { title: 'Financial Statements', icon: 'BarChartOutlined', routes: ['/reports/trial-balance', '/reports/profit-and-loss', '/reports/balance-sheet', '/reports/cash-flow'] },
  { title: 'Ledgers and Registers', icon: 'ReadOutlined', routes: ['/reports/general-ledger', '/reports/account-ledger', '/reports/journal-register', '/reports/voucher-register', '/reports/transaction-summary'] },
  { title: 'Receivable and Payable', icon: 'ContactsOutlined', routes: ['/reports/receivable-ageing', '/reports/payable-ageing', '/reports/customer-statement', '/reports/supplier-statement'] },
  { title: 'Sales and Purchases', icon: 'ShoppingCartOutlined', routes: ['/reports/sales-register', '/reports/purchase-register', '/reports/gst-summary', '/reports/order-book'] },
  { title: 'Stock and Metal', icon: 'GoldOutlined', routes: ['/reports/stock-summary', '/reports/stock-ledger', '/reports/karigar-metal', '/reports/board-rate-history'] },
  { title: 'Report Administration', icon: 'DatabaseOutlined', routes: ['/reports/layouts', '/reports/projections', '/reports/operational-reconciliation'] },

  { title: 'System Settings', icon: 'SettingOutlined', routes: ['/administration/organizations', '/administration/users', '/administration/roles', '/administration/settings', '/administration/menu', '/administration/notification-templates', '/administration/party-migration'] },
  { title: 'Audit Log', icon: 'SafetyCertificateOutlined', routes: ['/administration/audit-log', '/administration/email-log'] },
];

export const DASHBOARD_ROUTE = '/';

/**
 * Groups of the dashboard module (docs/UI/reference/dashboard_ui.jpeg): the dashboard plus shortcuts to existing report
 * pages. A shortcut only appears when the page is in the user's own menu.
 */
export const DASHBOARD_GROUPS: readonly MenuGroupDefinition[] = [
  { title: 'Dashboard', icon: 'AppstoreOutlined', routes: [DASHBOARD_ROUTE, '/reports/cash-flow', '/reports/profit-and-loss', '/reports/balance-sheet'] },
];

interface ModuleLabel {
  readonly title: string;
  readonly icon: string;
}

/**
 * How modules are shown, by menu code, while the server menu still has their standard name or icon. An administrator's
 * own choice in the menu configuration is kept.
 */
export const MODULE_LABELS: Readonly<Record<string, { readonly standard: ModuleLabel; readonly shown: ModuleLabel }>> = {
  overview: { standard: { title: 'Overview', icon: 'DashboardOutlined' }, shown: { title: 'Dashboard', icon: 'AppstoreOutlined' } },
  administration: { standard: { title: 'Administration', icon: 'SettingOutlined' }, shown: { title: 'System Settings', icon: 'SettingOutlined' } },
};

/** Menu code of the module whose groups stay at the bottom of the sidebar. */
export const SETTINGS_MODULE_CODE = 'administration';
