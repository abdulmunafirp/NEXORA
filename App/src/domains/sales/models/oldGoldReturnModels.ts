/** Old-gold balance returns (OldGoldExchange.md §3, Phase 4 C14b): API shapes of the Sales service. */
import type { CustomerMetalLedgerRow, OldGoldAccountOption, OldGoldStatus } from './oldGoldModels';
import type { AccountingStatus, AdvanceMode } from './salesModels';

/** Cash or Bank: the balance paid at today's fine rate. Gold: fine gold given back from lots of the branch. */
export type OldGoldReturnMode = 'Cash' | 'Bank' | 'Gold';
export type OldGoldReturnStockStatus = 'None' | 'Pending' | 'Issued' | 'Failed';

export const OLD_GOLD_RETURN_MODES: readonly OldGoldReturnMode[] = ['Cash', 'Bank', 'Gold'];
export const OLD_GOLD_RETURN_STOCK_STATUSES: readonly OldGoldReturnStockStatus[] = ['None', 'Pending', 'Issued', 'Failed'];
export const RETURN_MODE_LABELS: Readonly<Record<OldGoldReturnMode, string>> = { Cash: 'Cash', Bank: 'Bank', Gold: 'In gold' };
export const RETURN_STOCK_LABELS: Readonly<Record<OldGoldReturnStockStatus, string>> = {
  None: 'No stock', Pending: 'Issuing', Issued: 'Given out', Failed: 'Not issued (refused)',
};
export const RETURN_STOCK_COLORS: Readonly<Record<OldGoldReturnStockStatus, string>> = { None: 'default', Pending: 'processing', Issued: 'green', Failed: 'red' };
/** The payment modes of a Bank return (every advance mode but cash). */
export const RETURN_BANK_MODES: readonly AdvanceMode[] = ['Card', 'Upi', 'BankTransfer', 'Cheque'];

/** A lot given back; `cost` only with inventory.cost.view. */
export interface OldGoldReturnLine {
  readonly id: string;
  readonly lineNo: number;
  readonly lotId: string;
  readonly lotNumber: string;
  readonly categoryCode: string;
  readonly purityCode: string | null;
  readonly purityPercent: number;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly cost: number | null;
}

/** The return; carried value released, cost and gain / loss only with inventory.cost.view. */
export interface OldGoldReturn {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: OldGoldStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly returnDate: string;
  readonly mode: OldGoldReturnMode;
  readonly paymentMode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly bankAccountKind: string | null;
  readonly paymentReference: string | null;
  readonly fineWeight: number;
  readonly fineRate: number;
  readonly amount: number;
  readonly carriedReleased: number | null;
  readonly cost: number | null;
  readonly gainLoss: number | null;
  readonly note: string | null;
  readonly rejectionReason: string | null;
  readonly submittedAt: string | null;
  readonly submittedBy: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly stockStatus: OldGoldReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly rowVersion: number;
  readonly lines: readonly OldGoldReturnLine[];
  readonly ledger: readonly CustomerMetalLedgerRow[];
}

export interface OldGoldReturnSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: OldGoldStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerName: string;
  readonly customerCode: string;
  readonly returnDate: string;
  readonly mode: OldGoldReturnMode;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly amount: number;
  readonly lineCount: number;
  readonly paymentMode: AdvanceMode | null;
  readonly stockStatus: OldGoldReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
}

export interface OldGoldReturnLineInput {
  readonly lotId: string | null;
  readonly grossWeight: number | null;
}

/** As entered; the date is always today and every figure is the server's. */
export interface OldGoldReturnInput {
  readonly unitId: string | null;
  readonly customerId: string | null;
  readonly metalId: string | null;
  readonly fineWeight: number | null;
  readonly mode: OldGoldReturnMode | null;
  readonly paymentMode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly paymentReference: string | null;
  readonly note: string | null;
  readonly lines: readonly OldGoldReturnLineInput[];
}

export interface OldGoldReturnPreviewLine {
  readonly lineNo: number;
  readonly lotId: string;
  readonly lotNumber: string;
  readonly purityPercent: number;
  readonly grossWeight: number;
  readonly fineWeight: number;
}

/** The server's figures: the open balance (less returns waiting for approval); Cash / Bank the rate and amount; Gold the lots' fine. */
export interface OldGoldReturnPreview {
  readonly metalCode: string;
  readonly balanceFine: number;
  readonly availableFine: number;
  readonly balanceCarriedValue: number | null;
  readonly fineWeight: number;
  readonly basisPurityCode: string | null;
  readonly basisRate: number | null;
  readonly fineRate: number | null;
  readonly amount: number | null;
  readonly carriedReleased: number | null;
  readonly gainLoss: number | null;
  readonly lines: readonly OldGoldReturnPreviewLine[];
  readonly lotFine: number;
}

export interface OldGoldReturnBalance {
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly availableFine: number;
  readonly carriedValue: number | null;
}

export interface OldGoldReturnLot {
  readonly id: string;
  readonly lotNo: string;
  readonly categoryCode: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number;
  readonly openGrossWeight: number;
  readonly openFineWeight: number;
}

/** The Return balance drawer's options for a branch, a customer and (Gold) a metal. */
export interface OldGoldReturnFormOptions {
  readonly balances: readonly OldGoldReturnBalance[];
  readonly bankAccounts: readonly OldGoldAccountOption[];
  readonly lots: readonly OldGoldReturnLot[];
}

export interface OldGoldReturnPrint {
  readonly return: OldGoldReturn;
  readonly unitCode: string;
  readonly unitName: string;
  readonly companyName: string;
}
