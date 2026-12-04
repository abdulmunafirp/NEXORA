import type { PagedResult } from '@/shared/api/apiTypes';
import type { ReportMeta } from './reportModels';

/** Answer types of the register and sub-ledger reports (RegistersAndSubledgerReports.md §1, §3; C6 plan §2.5). */

// ---- Journal register ------------------------------------------------------------------------------------------------

export interface RegisterRow {
  readonly journalId: string;
  readonly number: string;
  readonly type: string;
  readonly journalClass: string;
  readonly date: string;
  readonly narration: string | null;
  readonly headerUnitId: string;
  readonly headerUnitCode: string | null;
  readonly sourceModule: string;
  readonly sourceDocumentType: string | null;
  readonly sourceDocumentId: string | null;
  readonly postedAt: string;
  readonly postedBy: string | null;
  /** Posted or Reversed. */
  readonly status: string;
  readonly reversalOfNumber: string | null;
  readonly reversedByNumber: string | null;
  readonly reversedOn: string | null;
  readonly debit: number;
  readonly credit: number;
}

export interface JournalRegister {
  readonly from: string;
  readonly to: string;
  readonly journals: PagedResult<RegisterRow>;
  readonly totalDebit: number;
  readonly totalCredit: number;
  readonly meta: ReportMeta;
}

// ---- Voucher register ------------------------------------------------------------------------------------------------

export interface VoucherRow {
  readonly journalId: string;
  readonly number: string;
  readonly type: string;
  readonly date: string;
  readonly mode: string | null;
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly counterBankAccountId: string | null;
  readonly counterBankAccountName: string | null;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly payee: string | null;
  readonly partyId: string | null;
  readonly partyName: string | null;
  readonly amount: number;
  readonly narration: string | null;
  readonly status: string;
  readonly reversedByNumber: string | null;
}

export interface VoucherTotal {
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly type: string;
  readonly count: number;
  readonly amount: number;
}

export interface VoucherRegister {
  readonly from: string;
  readonly to: string;
  readonly vouchers: PagedResult<VoucherRow>;
  readonly totals: readonly VoucherTotal[];
  readonly totalReceipts: number;
  readonly totalPayments: number;
  readonly meta: ReportMeta;
}

// ---- Transaction summary ---------------------------------------------------------------------------------------------

export interface SummaryRow {
  readonly key: string | null;
  readonly label: string | null;
  readonly thenKey: string | null;
  readonly thenLabel: string | null;
  readonly lines: number;
  readonly debit: number;
  readonly credit: number;
  readonly net: number;
}

export interface TransactionSummary {
  readonly from: string;
  readonly to: string;
  readonly groupBy: string;
  readonly thenBy: string | null;
  readonly rows: readonly SummaryRow[];
  readonly lines: number;
  readonly debit: number;
  readonly credit: number;
  readonly meta: ReportMeta;
}

// ---- Ageing ----------------------------------------------------------------------------------------------------------

export type SubledgerLedger = 'receivable' | 'payable';

export interface AgeingItem {
  readonly id: string;
  readonly journalNumber: string;
  readonly kind: string;
  readonly documentRef: string | null;
  readonly documentDate: string;
  readonly dueDate: string;
  readonly days: number;
  readonly bucket: string;
  readonly openAmount: number;
  readonly unallocated: boolean;
}

export interface AgeingRow {
  /** Party id, category or unit id (by the grouping); "total" for the totals row. */
  readonly key: string;
  readonly label: string;
  readonly category: string | null;
  /** One amount per bucket label. */
  readonly buckets: readonly number[];
  readonly aged: number;
  readonly unallocated: number;
  readonly balance: number;
  readonly items: readonly AgeingItem[] | null;
}

export interface AgeingReconciliation {
  readonly ledgerAccountId: string;
  readonly accountCode: string | null;
  readonly accountName: string | null;
  readonly openItems: number;
  readonly ledgerBalance: number;
  readonly difference: number;
  readonly flagged: boolean;
}

export interface Ageing {
  readonly ledger: SubledgerLedger;
  readonly asOf: string;
  readonly basis: string;
  readonly groupBy: string;
  readonly bucketLabels: readonly string[];
  readonly rows: readonly AgeingRow[];
  readonly totals: AgeingRow;
  /** Empty when the answer is filtered to parties or categories. */
  readonly reconciliation: readonly AgeingReconciliation[];
  /** Only for today's date: the history gives the projected open amounts. */
  readonly openItemsConsistent: boolean | null;
  readonly settingsFallback: boolean;
  readonly meta: ReportMeta;
}

// ---- Party statement -------------------------------------------------------------------------------------------------

export interface StatementTransaction {
  readonly date: string;
  readonly journalId: string;
  readonly journalNumber: string;
  readonly journalType: string;
  readonly documentRef: string | null;
  readonly description: string;
  readonly unitId: string;
  readonly debit: number;
  readonly credit: number;
  readonly balance: number;
}

export interface StatementAllocation {
  readonly id: string;
  readonly allocatedOn: string;
  readonly reversedOn: string | null;
  readonly amount: number;
  readonly source: string;
  readonly debitJournalNumber: string;
  readonly debitDocumentRef: string | null;
  readonly creditJournalNumber: string;
  readonly creditDocumentRef: string | null;
}

/** Balances signed as the ledger shows them (receivable debit-positive, payable credit-positive). */
export interface PartyStatement {
  readonly partyId: string;
  readonly partyCode: string;
  readonly partyName: string;
  readonly partyType: string;
  readonly ledger: SubledgerLedger;
  readonly from: string;
  readonly to: string;
  readonly openingBalance: number;
  readonly transactions: readonly StatementTransaction[];
  readonly totalDebit: number;
  readonly totalCredit: number;
  readonly closingBalance: number;
  readonly allocations: readonly StatementAllocation[];
  readonly bucketLabels: readonly string[];
  readonly openItems: readonly AgeingItem[];
  readonly openItemsTotal: number;
  readonly difference: number;
  readonly flagged: boolean;
  readonly settingsFallback: boolean;
  readonly meta: ReportMeta;
}

// ---- Choices ---------------------------------------------------------------------------------------------------------

/** Journal types of the register (API RegisterTypes.Journal). */
export const JOURNAL_TYPES = ['General', 'Reversal', 'Receipt', 'Payment', 'Contra', 'Opening', 'Closing', 'Auto'] as const;
export const VOUCHER_TYPES = ['Receipt', 'Payment', 'Contra'] as const;
export const VOUCHER_MODES = ['Bank', 'Cash'] as const;
/** Grouping dimensions of the transaction summary (API SummaryDimensions). */
export const SUMMARY_DIMENSIONS = [
  { value: 'account', label: 'Account' },
  { value: 'journalType', label: 'Journal type' },
  { value: 'sourceModule', label: 'Source module' },
  { value: 'period', label: 'Period' },
] as const;
export const AGEING_GROUPS = [{ value: 'party', label: 'Party' }, { value: 'category', label: 'Category' }, { value: 'branch', label: 'Branch' }] as const;
export const AGEING_BASES = [{ value: 'DueDate', label: 'Due date' }, { value: 'DocumentDate', label: 'Document date' }] as const;
