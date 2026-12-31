/** Operational reconciliation (OperationalAccountingEvents.md §3–§4, C11b). */
export const OperationalPermissions = {
  view: 'reports.reconciliation.view',
  run: 'reports.reconciliation.run',
} as const;

/** C14b: C = customer metal (old-gold) payable ↔ GL. */
export type OperationalCheck = 'D' | 'S' | 'M' | 'C' | 'O' | 'K' | 'J';
export type OperationalOutcome = 'Running' | 'Matched' | 'Drift' | 'Failed';

export interface OperationalRun {
  readonly id: string;
  readonly trigger: string;
  readonly outcome: OperationalOutcome;
  readonly windowFrom: string;
  readonly windowTo: string;
  readonly documentsChecked: number;
  readonly differencesDocuments: number;
  readonly differencesStock: number;
  readonly differencesPayable: number;
  readonly differencesOpenItems: number;
  readonly differencesStockLegs: number;
  readonly stockExpected: number | null;
  readonly stockGl: number | null;
  readonly payableExpected: number | null;
  readonly payableGl: number | null;
  readonly differencesCustomerMetal: number;
  readonly customerMetalExpected: number | null;
  readonly customerMetalGl: number | null;
  /** False when check C was not applicable (old gold not used by the company): neither drift nor Matched. */
  readonly customerMetalApplicable: boolean;
  readonly accrualUnbilled: number | null;
  readonly accrualGl: number | null;
  readonly openExceptions: number;
  readonly pendingEvents: number;
  readonly truncated: boolean;
  readonly failureReason: string | null;
  readonly requestedByName: string | null;
  readonly startedAt: string;
  readonly finishedAt: string | null;
}

export interface OperationalDifference {
  readonly seq: number;
  readonly check: OperationalCheck;
  readonly kind: string;
  readonly information: boolean;
  readonly sourceModule: string | null;
  readonly documentType: string | null;
  readonly documentId: string | null;
  readonly documentNumber: string | null;
  readonly sourceEventId: string | null;
  readonly journalId: string | null;
  readonly journalNumber: string | null;
  readonly ledgerAccountId: string | null;
  readonly account: string | null;
  readonly expected: number | null;
  readonly actual: number | null;
  readonly difference: number | null;
  readonly message: string;
}

export interface OperationalCheckStatus {
  readonly check: OperationalCheck;
  /** NotApplicable: check C of a company that does not use old gold (neutral). */
  readonly status: 'Matched' | 'Drift' | 'NotRun' | 'NotApplicable';
  readonly differences: number;
  readonly checkedAt: string | null;
}

export interface OperationalStatus {
  readonly checks: readonly OperationalCheckStatus[];
  readonly latestRun: OperationalRun | null;
  readonly latestFinishedRun: OperationalRun | null;
  readonly openExceptions: number;
  readonly pendingEvents: number;
  readonly scheduledRuns: boolean;
  readonly intervalMinutes: number;
  readonly lookbackDays: number;
}

export const CHECK_LABEL: Readonly<Record<OperationalCheck, string>> = {
  D: 'Documents ↔ journals',
  S: 'Stock ↔ GL',
  M: 'Karigar metal payable ↔ GL',
  C: 'Customer old-gold payable ↔ GL',
  O: 'Open items ↔ control accounts',
  K: 'Stock legs',
  J: 'Job-work accrual (information)',
};

export const KIND_LABEL: Readonly<Record<string, string>> = {
  EventMissing: 'Event missing',
  JournalMissing: 'Journal missing',
  AnswerMissing: 'Answer missing',
  StatusMismatch: 'Status mismatch',
  JournalWithoutDocument: 'Journal without document',
  DuplicateJournal: 'Duplicate journal',
  StockValue: 'Stock value',
  StockAccount: 'Stock account',
  StockLocation: 'Stock by location type',
  MetalPayable: 'Metal payable',
  CustomerMetalPayable: 'Customer old-gold payable',
  CustomerMetalMapping: 'Old-gold mapping missing',
  CustomerMetalNotApplicable: 'Not applicable',
  OpenItems: 'Open items',
  StockPending: 'Stock pending',
  StockFailed: 'Stock failed',
  JobWorkAccrual: 'Job-work accrual',
  UnbilledJobWork: 'Unbilled job work',
};

/** The list screen of a source document type (there is no per-document route). */
export const DOCUMENT_SCREEN: Readonly<Record<string, string>> = {
  SalesInvoice: '/sales/invoices',
  SalesReturn: '/sales/returns',
  OldGoldReceipt: '/sales/old-gold',
  OldGoldReturn: '/sales/old-gold',
  CustomerReceipt: '/sales/receipts',
  CustomerRefund: '/sales/receipts',
  SalesAdvance: '/sales/orders',
  SalesOrderCancellation: '/sales/orders',
  SupplierBill: '/purchasing/bills',
  SupplierPayment: '/purchasing/payments',
  PurchaseReturn: '/purchasing/returns',
  JobReceipt: '/purchasing/job-work',
  MetalIssue: '/purchasing/karigar-metal',
  MetalReturn: '/purchasing/karigar-metal',
  MetalSettlement: '/purchasing/karigar-metal',
  StockAdjustment: '/inventory/adjustments',
  Melt: '/inventory/melting',
};

/** Differences of the check D, S, M, C, O and K counters of a run (J never counts, OR-R11). */
export const DRIFT_COUNT = (r: OperationalRun): number =>
  r.differencesDocuments + r.differencesStock + r.differencesPayable + r.differencesCustomerMetal + r.differencesOpenItems + r.differencesStockLegs;
