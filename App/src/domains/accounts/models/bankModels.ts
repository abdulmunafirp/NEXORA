/** Bank and cash accounts (CashAndBank.md §1.1–§1.2) as returned by the Accounting Engine. */

export type BankAccountKind = 'Bank' | 'Cash';

export interface BankAccount {
  readonly id: string;
  readonly kind: BankAccountKind;
  readonly ledgerAccountId: string;
  readonly ledgerAccountCode: string | null;
  readonly ledgerAccountName: string | null;
  readonly name: string;
  readonly bankName: string | null;
  readonly branchName: string | null;
  readonly accountNumberMasked: string | null;
  readonly routingCode: string | null;
  readonly currencyCode: string;
  readonly active: boolean;
  readonly bookBalance: number;
  readonly isUsed: boolean;
  readonly rowVersion: number;
}

export interface BankAccountRequest {
  readonly kind: BankAccountKind;
  readonly ledgerAccountId: string;
  readonly name: string;
  readonly bankName: string | null;
  readonly branchName: string | null;
  readonly accountNumber: string | null;
  readonly routingCode: string | null;
}

/** A bank / cash account offered on vouchers. */
export interface BankAccountOption {
  readonly id: string;
  readonly kind: BankAccountKind;
  readonly name: string;
  readonly ledgerAccountId: string;
}

export interface BankTransaction {
  readonly glEntryId: string;
  readonly postingDate: string;
  readonly journalNumber: string;
  readonly journalType: string;
  readonly journalId: string;
  readonly description: string;
  readonly debit: number;
  readonly credit: number;
  readonly balance: number;
  /** Cleared by a completed bank reconciliation. */
  readonly cleared: boolean;
  readonly clearedDate: string | null;
}

export interface BankTransactions {
  readonly bankAccountId: string;
  readonly from: string;
  readonly to: string;
  readonly openingBalance: number;
  readonly lines: readonly BankTransaction[];
  readonly closingBalance: number;
}

export const BankLimits = { name: 200, accountNumber: 34, routingCode: 20 } as const;
