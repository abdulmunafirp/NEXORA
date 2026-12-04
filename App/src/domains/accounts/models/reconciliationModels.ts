/** Bank reconciliation (CashAndBank.md §1.3) as returned by the Accounting Engine. */

export type ReconciliationStatus = 'Draft' | 'Completed';

export interface ReconciliationSummary {
  readonly id: string;
  readonly bankAccountId: string;
  readonly statementDate: string;
  readonly statementBalance: number;
  readonly status: ReconciliationStatus;
  /** Frozen at completion. */
  readonly bookBalance: number | null;
  readonly unclearedTotal: number | null;
  readonly completedAt: string | null;
  readonly completedBy: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
}

/** A GL row of the bank account's ledger account up to the statement date that is not cleared elsewhere. */
export interface ReconciliationRow {
  readonly glEntryId: string;
  readonly postingDate: string;
  readonly journalNumber: string;
  readonly journalType: string;
  readonly journalId: string;
  readonly description: string;
  readonly debit: number;
  readonly credit: number;
  readonly cleared: boolean;
  readonly clearedDate: string | null;
}

export interface StatementLine {
  readonly date: string;
  readonly description: string;
  readonly amount: number;
}

export interface Reconciliation {
  readonly reconciliation: ReconciliationSummary;
  readonly bankAccountName: string;
  readonly currencyCode: string;
  readonly rows: readonly ReconciliationRow[];
  readonly statementLines: readonly StatementLine[];
  readonly bookBalance: number;
  readonly unclearedTotal: number;
  readonly adjustedBalance: number;
  /** Statement balance − (book balance − uncleared); complete needs 0. */
  readonly difference: number;
  readonly canReopen: boolean;
}

export interface ReconciliationItemsRequest {
  readonly cleared: readonly { readonly glEntryId: string; readonly clearedDate: string }[];
  readonly statementLines: readonly StatementLine[];
  readonly statementBalance: number;
  readonly rowVersion: number;
}

export const RECONCILIATION_STATUS_VIEW: Readonly<Record<ReconciliationStatus, { readonly color: string; readonly label: string }>> = {
  Draft: { color: 'processing', label: 'Draft' },
  Completed: { color: 'success', label: 'Completed' },
};

export const ReconciliationLimits = { description: 200, reasonMin: 5, reason: 500, statementLines: 500 } as const;
