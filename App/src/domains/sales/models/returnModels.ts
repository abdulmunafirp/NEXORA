/** Sales returns / GST credit notes (SalesReturnsAndReceipts.md §5 – §6, Phase 4 C10b): API shapes of the Sales service. */
import type { SalesInvoiceSeller } from './invoiceModels';
import { MODE_LABELS, type AccountingStatus, type AdvanceMode } from './salesModels';

export const ReturnPermissions = {
  view: 'sales.return.view',
  create: 'sales.return.create',
  post: 'sales.return.post',
  export: 'sales.return.export',
  print: 'sales.return.print',
} as const;

/** How the credit note is settled: money back (from a bank or cash account) or credit left on a named customer's account. */
export type ReturnTenderMode = AdvanceMode | 'Credit';
export const RETURN_TENDER_LABELS: Readonly<Record<ReturnTenderMode, string>> = { ...MODE_LABELS, Credit: 'Credit note (kept on account)' };
export const RETURN_TENDER_MODES: readonly ReturnTenderMode[] = ['Cash', 'Card', 'Upi', 'BankTransfer', 'Cheque', 'Credit'];

export type SalesReturnStatus = 'Draft' | 'Submitted' | 'Posted' | 'Rejected' | 'Cancelled';
export type SalesReturnStockStatus = 'None' | 'Pending' | 'Returned' | 'Failed';

export const RETURN_STATUSES: readonly SalesReturnStatus[] = ['Draft', 'Submitted', 'Posted', 'Rejected', 'Cancelled'];
export const RETURN_STOCK_STATUSES: readonly SalesReturnStockStatus[] = ['None', 'Pending', 'Returned', 'Failed'];
export const RETURN_STATUS_LABELS: Readonly<Record<SalesReturnStatus, string>> = {
  Draft: 'Draft', Submitted: 'Being posted', Posted: 'Posted', Rejected: 'Rejected', Cancelled: 'Cancelled',
};
export const RETURN_STATUS_COLORS: Readonly<Record<SalesReturnStatus, string>> = {
  Draft: 'default', Submitted: 'orange', Posted: 'green', Rejected: 'red', Cancelled: 'default',
};
export const RETURN_STOCK_LABELS: Readonly<Record<SalesReturnStockStatus, string>> = {
  None: 'Not returned', Pending: 'Returning', Returned: 'Back in stock', Failed: 'Not returned (refused)',
};
export const RETURN_STOCK_COLORS: Readonly<Record<SalesReturnStockStatus, string>> = { None: 'default', Pending: 'processing', Returned: 'green', Failed: 'red' };

/** A returned line with the invoice line's stored figures; `cost` only with inventory.cost.view. */
export interface SalesReturnLine {
  readonly id: string;
  readonly lineNo: number;
  readonly invoiceLineId: string;
  readonly invoiceLineNo: number;
  readonly pieceId: string;
  readonly tagNo: string;
  readonly huid: string | null;
  readonly description: string;
  readonly categoryCode: string;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly discount: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly taxable: number;
  readonly tax: number;
  readonly hsnCode: string | null;
  readonly cost: number | null;
}

export interface SalesReturnTender {
  readonly id: string;
  readonly lineNo: number;
  readonly mode: ReturnTenderMode;
  readonly amount: number;
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly bankAccountKind: string | null;
  readonly reference: string | null;
}

/** The credit note figures (as the server computes them from the invoice). */
export interface ReturnFigures {
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly discount: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly tax: number;
  readonly roundOff: number;
  readonly total: number;
  readonly invoiceOpen: number;
}

export interface SalesReturn extends ReturnFigures {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesReturnStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly invoiceId: string;
  readonly invoiceNumber: string;
  readonly invoiceDate: string;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly customerGstin: string | null;
  readonly customerStateCode: string | null;
  readonly returnDate: string;
  readonly reason: string;
  readonly refunded: number;
  readonly credit: number;
  readonly rejectionReason: string | null;
  readonly submittedAt: string | null;
  readonly submittedBy: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly stockStatus: SalesReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly SalesReturnLine[];
  readonly tenders: readonly SalesReturnTender[];
}

/** A row of the list and the export: the walk-in mobile masked. */
export interface SalesReturnSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesReturnStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly invoiceId: string;
  readonly invoiceNumber: string;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly returnDate: string;
  readonly lineCount: number;
  readonly taxable: number;
  readonly tax: number;
  readonly total: number;
  readonly refunded: number;
  readonly credit: number;
  readonly stockStatus: SalesReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly createdAt: string;
}

/** A return listed on its invoice's detail. */
export interface SalesInvoiceReturnRef {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesReturnStatus;
  readonly returnDate: string;
  readonly total: number;
  readonly stockStatus: SalesReturnStockStatus;
}

export interface ReturnableLine {
  readonly invoiceLineId: string;
  readonly lineNo: number;
  readonly kind: string;
  readonly tagNo: string | null;
  readonly huid: string | null;
  readonly description: string;
  readonly categoryCode: string;
  readonly purityCode: string | null;
  readonly netWeight: number;
  readonly taxable: number;
  readonly tax: number;
  readonly lineValue: number;
  readonly returnable: boolean;
  /** The return holding the line, or why it cannot be returned. */
  readonly heldBy: string | null;
}

export interface ReturnableInvoice {
  readonly invoiceId: string;
  readonly invoiceNumber: string;
  readonly invoiceDate: string;
  readonly unitId: string;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly total: number;
  /** The last day a return is taken; null = no window. */
  readonly windowEnds: string | null;
  readonly windowOpen: boolean;
  readonly stockStatus: string;
  readonly creditAllowed: boolean;
  readonly lines: readonly ReturnableLine[];
}

/** The figures of the chosen lines with the refund limits: refunds up to `refundableMax`, cash up to `cashRefundable`. */
export interface SalesReturnPreview extends ReturnFigures {
  readonly refundableMax: number;
  readonly cashRefundable: number;
}

export interface SalesReturnTenderInput {
  readonly mode: ReturnTenderMode | null;
  readonly amount: number | null;
  readonly bankAccountId: string | null;
  readonly reference: string | null;
}

export interface SalesReturnInput {
  readonly invoiceId: string | null;
  readonly reason: string | null;
  readonly invoiceLineIds: readonly string[];
  readonly tenders: readonly SalesReturnTenderInput[];
}

export interface SalesReturnPrint {
  readonly return: SalesReturn;
  readonly seller: SalesInvoiceSeller;
  readonly companyName: string;
}
