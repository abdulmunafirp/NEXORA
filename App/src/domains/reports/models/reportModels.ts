import type { PagedResult } from '@/shared/api/apiTypes';

/** Answer types of the Reporting report APIs (FinancialReports.md §1.2–§1.6, Phase3_C6_Task_Plan.md §2). */

/** Report keys of the viewer (also the `export-log` keys and the route names under /reports). */
export type ReportKey =
  | 'trial-balance' | 'profit-and-loss' | 'balance-sheet' | 'cash-flow' | 'general-ledger' | 'account-ledger'
  | 'journal-register' | 'voucher-register' | 'transaction-summary' | 'receivable-ageing' | 'payable-ageing' | 'receivable-statement' | 'payable-statement'
  | 'sales-register' | 'purchase-register' | 'gst-summary' | 'order-book'
  | 'stock-summary' | 'stock-ledger' | 'karigar-metal' | 'board-rate-history';

export type ReportFamily = 'statements' | 'ledger' | 'registers' | 'receivables' | 'payables' | 'sales' | 'purchases' | 'gst' | 'stock';

export const REPORT_FAMILY: Readonly<Record<ReportKey, ReportFamily>> = {
  'trial-balance': 'statements',
  'profit-and-loss': 'statements',
  'balance-sheet': 'statements',
  'cash-flow': 'statements',
  'general-ledger': 'ledger',
  'account-ledger': 'ledger',
  'journal-register': 'registers',
  'voucher-register': 'registers',
  'transaction-summary': 'registers',
  'receivable-ageing': 'receivables',
  'receivable-statement': 'receivables',
  'payable-ageing': 'payables',
  'payable-statement': 'payables',
  'sales-register': 'sales',
  'order-book': 'sales',
  'purchase-register': 'purchases',
  'gst-summary': 'gst',
  'stock-summary': 'stock',
  'stock-ledger': 'stock',
  'board-rate-history': 'stock',
  'karigar-metal': 'purchases',
};

export const REPORT_TITLES: Readonly<Record<ReportKey, string>> = {
  'trial-balance': 'Trial balance',
  'profit-and-loss': 'Profit and loss',
  'balance-sheet': 'Balance sheet',
  'cash-flow': 'Cash flow',
  'general-ledger': 'General ledger',
  'account-ledger': 'Account ledger',
  'journal-register': 'Journal register',
  'voucher-register': 'Voucher register',
  'transaction-summary': 'Transaction summary',
  'receivable-ageing': 'Receivable ageing',
  'payable-ageing': 'Payable ageing',
  'receivable-statement': 'Customer statement',
  'payable-statement': 'Supplier statement',
  'sales-register': 'Sales register',
  'purchase-register': 'Purchase register',
  'gst-summary': 'GST summary',
  'order-book': 'Order book',
  'stock-summary': 'Stock summary',
  'stock-ledger': 'Stock ledger',
  'karigar-metal': 'Karigar metal balances',
  'board-rate-history': 'Board-rate history',
};

/**
 * API path of a report under /api/v1/reports when it differs from its key: the receivable / payable reports have one route
 * per ledger (RegistersAndSubledgerReports.md §3). The key stays the `export-log` and form key.
 */
const REPORT_API_PATHS: Partial<Readonly<Record<ReportKey, string>>> = {
  'receivable-ageing': 'receivables/ageing',
  'payable-ageing': 'payables/ageing',
  'receivable-statement': 'receivables/party-statement',
  'payable-statement': 'payables/party-statement',
};

export const reportApiPath = (report: ReportKey): string => REPORT_API_PATHS[report] ?? report;

/** Permission keys of the report screens (Phase3_Overview.md §4.5; export / print with C6). */
export const ReportViewerPermissions = {
  statementsView: 'reports.statements.view',
  ledgerView: 'reports.ledger.view',
  registersView: 'reports.registers.view',
  receivablesView: 'reports.receivables.view',
  payablesView: 'reports.payables.view',
  layoutView: 'reports.layout.view',
  layoutConfigure: 'reports.layout.configure',
  projectionView: 'reports.projection.view',
  salesView: 'reports.sales.view',
  purchasesView: 'reports.purchases.view',
  gstView: 'reports.gst.view',
  stockView: 'reports.stock.view',
} as const;

export const exportPermission = (family: ReportFamily) => `reports.${family}.export`;
export const printPermission = (family: ReportFamily) => `reports.${family}.print`;

export interface DeadLetterSummary {
  readonly ledger: number;
  readonly reference: number;
}

/** Freshness and integrity fields of every report answer (spec §1.2.5 / §1.2.6). */
export interface ReportMeta {
  readonly companyId: string;
  readonly generatedAt: string;
  readonly dataAsOf: string | null;
  readonly pendingPostings: number;
  readonly lagSeconds: number;
  readonly stale: boolean;
  readonly engineCheckedAt: string | null;
  readonly reconciliationStatus: string;
  readonly lastReconciledAt: string | null;
  readonly deadLetters: DeadLetterSummary | null;
  readonly referenceDataPending: boolean;
  readonly branchFiltered: boolean;
  readonly unitIds: readonly string[];
}

export interface ReportFormCompany {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly baseCurrencyCode: string | null;
  readonly status: string;
}

export interface ReportFormBranch {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isCompany: boolean;
}

export interface ReportFormYear {
  readonly id: string;
  readonly code: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly status: string;
}

export interface ReportFormPeriod {
  readonly id: string;
  readonly yearId: string;
  readonly number: number;
  readonly name: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly status: string;
}

export interface ReportFormAccount {
  readonly id: string;
  readonly groupId: string;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly normalBalance: string;
  readonly classificationCode: string;
  readonly cashFlowCategory: string;
  readonly isContra: boolean;
  readonly active: boolean;
  /** Bank, Cash, Receivable, Payable or null. */
  readonly controlKind: string | null;
}

export interface ReportFormGroup {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly parentId: string | null;
  readonly depth: number;
  readonly active: boolean;
}

export interface ReportFormClassification {
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly statement: string;
  readonly sortOrder: number;
}

/** Parameter lists of a report screen (GET /api/v1/reports/form?report=…). */
export interface ReportForm {
  readonly company: ReportFormCompany;
  readonly companyWide: boolean;
  readonly branches: readonly ReportFormBranch[];
  readonly years: readonly ReportFormYear[];
  readonly periods: readonly ReportFormPeriod[];
  readonly defaultPeriodId: string | null;
  readonly accounts: readonly ReportFormAccount[];
  readonly groups: readonly ReportFormGroup[];
  readonly maxGroupDepth: number;
  readonly classifications: readonly ReportFormClassification[];
  /** Distinct customer / supplier categories of the company (ageing filter). */
  readonly partyCategories: readonly string[];
  /** Item categories of the projected documents (sales / purchases / GST screens only; C12a). */
  readonly categories?: readonly ReportFormCategory[] | null;
  /** Inventory reference lists (stock, karigar and board-rate screens only; C12b). */
  readonly inventory?: InventoryReference | null;
  /** Karigars with metal entries (karigar metal screen only; C12b). */
  readonly karigars?: readonly ReportFormParty[] | null;
  /** Load status of the operational data (operational reports only); the lists are complete once it is Live or Rebuilding. */
  readonly operationalStatus?: string | null;
}

export interface InventoryMetal {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly active: boolean;
}

export interface InventoryPurity {
  readonly id: string;
  readonly metalId: string;
  readonly code: string;
  readonly name: string;
  readonly purityPercent: number;
  readonly isBasis: boolean;
  readonly sortOrder: number;
  readonly active: boolean;
}

export interface InventoryCategory {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: string;
  readonly active: boolean;
  readonly mainCategoryId: string | null;
  readonly mainCategoryCode: string | null;
  readonly mainCategoryName: string | null;
}

export interface InventoryLocation {
  readonly id: string;
  readonly unitId: string;
  readonly code: string;
  readonly name: string;
  readonly locationType: string;
  readonly partyId: string | null;
  readonly active: boolean;
}

/** The Inventory reference copies Reporting keeps (names of the stock reports and their filter lists). */
export interface InventoryReference {
  readonly metals: readonly InventoryMetal[];
  readonly purities: readonly InventoryPurity[];
  readonly categories: readonly InventoryCategory[];
  readonly locations: readonly InventoryLocation[];
}

/** An item category of the operational reports' category filter. */
export interface ReportFormCategory {
  readonly id: string;
  readonly code: string;
  /** Null while Reporting does not know the category yet. */
  readonly name: string | null;
  readonly mainCategoryId: string | null;
  readonly mainCategoryCode: string | null;
  readonly mainCategoryName: string | null;
}

export interface ReportFormParty {
  readonly id: string;
  readonly partyType: string;
  readonly code: string;
  readonly name: string;
  readonly active: boolean;
}

// ---- Trial balance ------------------------------------------------------------------------------------------------

export interface TrialBalanceBranch {
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly closingDebit: number;
  readonly closingCredit: number;
}

export interface ReportTrialBalanceRow {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly accountTypeCode: string;
  readonly normalBalance: string | null;
  readonly isGroup: boolean;
  readonly active: boolean;
  readonly isOpeningDifference: boolean;
  readonly isUnsynchronised: boolean;
  readonly openingDebit: number;
  readonly openingCredit: number;
  readonly periodDebit: number;
  readonly periodCredit: number;
  readonly closingDebit: number;
  readonly closingCredit: number;
  readonly branches: readonly TrialBalanceBranch[] | null;
}

export interface ReportTrialBalance {
  readonly mode: string;
  readonly asOf: string | null;
  readonly periodFrom: string | null;
  readonly periodTo: string | null;
  readonly from: string | null;
  readonly to: string | null;
  readonly level: string;
  readonly columns: string;
  readonly rows: readonly ReportTrialBalanceRow[];
  readonly totals: ReportTrialBalanceRow;
  readonly balanced: boolean;
  readonly branchFiltered: boolean;
  readonly meta: ReportMeta;
}

// ---- Statements -----------------------------------------------------------------------------------------------------

export interface StatementAmount {
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly amount: number;
}

export interface StatementAccount {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isUnsynchronised: boolean;
  readonly amount: number;
  readonly branches: readonly StatementAmount[] | null;
  readonly comparativeAmount: number | null;
  readonly variance: number | null;
}

export interface StatementLine {
  readonly code: string;
  readonly parentCode: string | null;
  readonly depth: number;
  readonly kind: string;
  readonly label: string;
  readonly amount: number | null;
  readonly flagged: boolean;
  readonly branches: readonly StatementAmount[] | null;
  readonly accounts: readonly StatementAccount[] | null;
  readonly comparativeAmount: number | null;
  readonly variance: number | null;
}

export interface StatementLayoutRef {
  readonly id: string;
  readonly standard: string;
  readonly name: string;
  readonly version: number;
  readonly isCompanyLayout: boolean;
}

export interface StatementComparative {
  readonly kind: string;
  readonly available: boolean;
  readonly reason: string | null;
  readonly periodFrom: string | null;
  readonly periodTo: string | null;
  readonly from: string | null;
  readonly to: string | null;
  readonly asOf: string | null;
  readonly netProfit: number | null;
  readonly currentProfit: number | null;
  readonly check: number | null;
  readonly cashMovement: number | null;
  readonly openingCash: number | null;
  readonly closingCash: number | null;
}

/** Fields every statement answer has (P&L, Balance Sheet, Cash Flow). */
export interface StatementReport {
  readonly level: string;
  readonly columns?: string;
  readonly layout: StatementLayoutRef;
  readonly lines: readonly StatementLine[];
  readonly unclassified: readonly StatementAccount[];
  readonly comparative: StatementComparative | null;
  readonly branchFiltered: boolean;
  readonly meta: ReportMeta;
}

export interface ProfitAndLoss extends StatementReport {
  readonly periodFrom: string;
  readonly periodTo: string;
  readonly from: string;
  readonly to: string;
  readonly columns: string;
  readonly netProfit: number;
}

export interface BalanceSheet extends StatementReport {
  readonly asOf: string;
  readonly currentProfit: number;
  readonly check: number;
  readonly checkPassed: boolean;
}

export interface CashFlow extends StatementReport {
  readonly periodFrom: string;
  readonly periodTo: string;
  readonly from: string;
  readonly to: string;
  readonly columns: string;
  readonly netProfit: number;
  readonly cashMovement: number;
  readonly check: number;
  readonly checkPassed: boolean;
  readonly openingCash: number;
  readonly closingCash: number;
  readonly cashReconciles: boolean;
  readonly notInCashFlow: readonly StatementAccount[];
}

// ---- Ledgers ---------------------------------------------------------------------------------------------------------

export interface LedgerReportAccount {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly normalBalance: string | null;
  readonly active: boolean;
  readonly isUnsynchronised: boolean;
  readonly openingBalance: number;
  readonly totalDebit: number;
  readonly totalCredit: number;
  readonly closingBalance: number;
}

export interface LedgerReportLine {
  readonly accountId: string;
  readonly postingDate: string;
  readonly journalId: string;
  readonly journalNumber: string;
  readonly journalType: string;
  readonly journalClass: string;
  readonly lineNo: number;
  readonly description: string;
  readonly partyId: string | null;
  readonly partyName: string | null;
  readonly documentRef: string | null;
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly debit: number;
  readonly credit: number;
  readonly runningBalance: number;
}

export interface LedgerReport {
  readonly from: string;
  readonly to: string;
  readonly partyId: string | null;
  readonly accounts: readonly LedgerReportAccount[];
  readonly lines: PagedResult<LedgerReportLine>;
  readonly meta: ReportMeta;
}

// ---- Export log ------------------------------------------------------------------------------------------------------

export type ReportExportFormat = 'csv' | 'pdf' | 'print';

export interface ReportExportRequest {
  readonly format: ReportExportFormat;
  readonly parameters: Readonly<Record<string, string | null>>;
  readonly rowCount: number;
  readonly unitIds: readonly string[];
}

export interface ReportExportAnswer {
  readonly allowed: boolean;
  readonly pdfMaxRows: number;
}

/** 503 retry of a report that is not ready yet (plan §2.1): every 5 s, at most 6 tries, then a Retry button. */
export const NOT_READY_RETRY_MS = 5_000;
export const NOT_READY_MAX_TRIES = 6;
/** Lines per page of the ledger screens and per request when an export fetches every page. */
export const LEDGER_PAGE_SIZE = 50;
/** The API's largest page (PagingLimits.MaxPageSize); the line cap itself is enforced by the server (413). */
export const LEDGER_EXPORT_PAGE_SIZE = 100;
