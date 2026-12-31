/** Sales tax invoices (SalesInvoices.md, Phase 4 C9a / C9b): API shapes of the Sales service. */
import type { SalesInvoiceReturnRef } from './returnModels';
import { MODE_LABELS, type AccountingStatus, type AdvanceMode, type SalesOrder, type SalesOrderAdvance } from './salesModels';

export const InvoicePermissions = {
  view: 'sales.invoice.view',
  create: 'sales.invoice.create',
  post: 'sales.invoice.post',
  export: 'sales.invoice.export',
  print: 'sales.invoice.print',
  overrideRate: 'sales.invoice.override-rate',
  discount: 'sales.invoice.discount',
  credit: 'sales.invoice.credit',
  costView: 'inventory.cost.view',
} as const;

/**
 * C9b: how an invoice is paid – money tenders, an open AR advance of the customer, or credit (named customers, sales.invoice.credit). C14b:
 * OldGold – the customer's old-gold balance applied (built by the server from the Old gold block, never entered as a tender row).
 */
export type TenderMode = AdvanceMode | 'Advance' | 'Credit' | 'OldGold';
export const TENDER_LABELS: Readonly<Record<TenderMode, string>> = { ...MODE_LABELS, Advance: 'Advance adjustment', Credit: 'Credit', OldGold: 'Old gold' };
export const isMoneyMode = (mode: TenderMode | null | undefined) => !!mode && mode !== 'Advance' && mode !== 'Credit' && mode !== 'OldGold';

export type InvoiceLineKind = 'Piece' | 'OrderPiece' | 'Service';
export type InvoiceRateSource = 'Board' | 'Override' | 'Locked';

export type SalesInvoiceStatus = 'Draft' | 'PendingApproval' | 'Posted' | 'Cancelled';
export type SalesStockStatus = 'None' | 'Pending' | 'Issued' | 'Failed';

export const INVOICE_STATUSES: readonly SalesInvoiceStatus[] = ['Draft', 'PendingApproval', 'Posted', 'Cancelled'];
export const STOCK_STATUSES: readonly SalesStockStatus[] = ['None', 'Pending', 'Issued', 'Failed'];

export const INVOICE_STATUS_LABELS: Readonly<Record<SalesInvoiceStatus, string>> = {
  Draft: 'Draft', PendingApproval: 'Pending approval', Posted: 'Posted', Cancelled: 'Cancelled',
};
export const INVOICE_STATUS_COLORS: Readonly<Record<SalesInvoiceStatus, string>> = {
  Draft: 'default', PendingApproval: 'orange', Posted: 'green', Cancelled: 'default',
};
export const STOCK_LABELS: Readonly<Record<SalesStockStatus, string>> = { None: 'Not issued', Pending: 'Issuing', Issued: 'Issued', Failed: 'Not issued (refused)' };
export const STOCK_COLORS: Readonly<Record<SalesStockStatus, string>> = { None: 'default', Pending: 'processing', Issued: 'green', Failed: 'red' };

/** Why a posting waits for Workflow (company limits on discounts and rate overrides). */
export const APPROVAL_REASON_LABELS: Readonly<Record<string, string>> = {
  Discount: 'Discount above the limit', RateOverride: 'Rate changed beyond the tolerance',
};

export interface SalesInvoiceLine {
  readonly id: string;
  readonly lineNo: number;
  readonly kind: InvoiceLineKind;
  readonly pieceId: string | null;
  readonly tagNo: string | null;
  readonly huid: string | null;
  readonly description: string;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly rateSource: InvoiceRateSource;
  readonly boardRate: number | null;
  readonly rate: number | null;
  readonly wastagePercent: number;
  readonly makingBasis: string;
  readonly makingValue: number;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly discount: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly taxable: number;
  readonly tax: number;
  readonly lineValue: number;
  readonly taxCode: string | null;
  readonly taxRatePercent: number;
  readonly hsnCode: string | null;
  /** Only with inventory.cost.view. */
  readonly cost: number | null;
  /** C9b: the order line sold; the locked rate and the weight priced at it (the rest at the board rate); a repair's charge. */
  readonly orderLineId: string | null;
  readonly lockedRate: number | null;
  readonly lockedWeight: number;
  readonly serviceCharge: number;
  /** C14b: the net weight and value covered by the customer's old gold. */
  readonly oldGoldCoveredNet?: number;
  readonly oldGoldCoveredValue?: number;
}

export interface SalesInvoiceTender {
  readonly id: string;
  readonly lineNo: number;
  readonly mode: TenderMode;
  readonly amount: number;
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly bankAccountKind: string | null;
  readonly reference: string | null;
  /** C9b: the AR advance adjusted; the due date of credit. */
  readonly advanceNumber: string | null;
  readonly dueDate: string | null;
  /** C14b: the old gold applied; the carried value released only with inventory.cost.view. */
  readonly oldGoldMetalId?: string | null;
  readonly oldGoldMetalCode?: string | null;
  readonly oldGoldFine?: number | null;
  readonly oldGoldCarried?: number | null;
}

export interface SalesInvoice {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesInvoiceStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly customerGstin: string | null;
  readonly customerStateCode: string | null;
  readonly customerRegistrationType: string | null;
  readonly invoiceDate: string;
  readonly interState: boolean;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly discount: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly serviceCharges: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly tax: number;
  readonly roundOff: number;
  readonly total: number;
  readonly tendered: number;
  readonly approvalReasons: string | null;
  readonly rejectionReason: string | null;
  /** C10a: the credit-limit warning recorded when the invoice was posted over the limit (action Warn). */
  readonly creditWarning?: string | null;
  readonly submittedAt: string | null;
  readonly submittedBy: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly stockStatus: SalesStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly modifiedAt: string | null;
  readonly modifiedBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly SalesInvoiceLine[];
  readonly tenders: readonly SalesInvoiceTender[];
  /** C9b: the order invoiced and the due date of a credit sale. */
  readonly orderId: string | null;
  readonly orderNumber: string | null;
  readonly dueDate: string | null;
  /** C10b: the returns of a posted invoice (the invoice itself never changes). */
  readonly returns?: readonly SalesInvoiceReturnRef[] | null;
}

export interface SalesInvoiceSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesInvoiceStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  /** Masked in lists and exports. */
  readonly walkInMobile: string | null;
  readonly invoiceDate: string;
  readonly lineCount: number;
  readonly netWeight: number;
  readonly taxable: number;
  readonly tax: number;
  readonly total: number;
  readonly paymentModes: string | null;
  readonly stockStatus: SalesStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly createdAt: string;
  readonly orderNumber: string | null;
  readonly dueDate: string | null;
}

export interface SalesInvoiceLineInput {
  /** null on a repair line of an order. */
  readonly tagNo: string | null;
  /** Only with sales.invoice.override-rate; null = the board rate. */
  readonly rate: number | null;
  /** Only with sales.invoice.discount; on the making charge. */
  readonly discount: number | null;
  readonly stoneValue: number | null;
  readonly description: string | null;
  /** C9b: the order line this piece (or repair) sells. */
  readonly orderLineId: string | null;
}

export interface SalesInvoiceTenderInput {
  readonly mode: TenderMode | null;
  readonly amount: number | null;
  /** Money tenders only. */
  readonly bankAccountId: string | null;
  readonly reference: string | null;
  /** Advance tenders: the AR number. */
  readonly advanceNumber: string | null;
}

export interface SalesInvoiceInput {
  readonly unitId: string | null;
  /** null = the branch's walk-in customer. */
  readonly customerId: string | null;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly lines: readonly SalesInvoiceLineInput[];
  readonly tenders: readonly SalesInvoiceTenderInput[];
  /** C9b: the order invoiced (its customer is the invoice's). */
  readonly orderId: string | null;
  /** C14b: the old gold applied (metal and fine weight); the server builds the OldGold tender. */
  readonly oldGold?: { readonly metalId: string; readonly fineWeight: number } | null;
}

export interface SalesInvoicePreviewLine {
  readonly lineNo: number;
  readonly tagNo: string | null;
  readonly huid: string | null;
  readonly description: string;
  readonly categoryCode: string;
  readonly purityCode: string | null;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly rateSource: InvoiceRateSource;
  readonly boardRate: number | null;
  readonly rate: number | null;
  readonly wastagePercent: number;
  readonly makingBasis: string;
  readonly makingValue: number;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly discount: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly taxable: number;
  readonly tax: number;
  readonly lineValue: number;
  readonly taxCode: string | null;
  readonly taxRatePercent: number;
  readonly kind: InvoiceLineKind;
  readonly orderLineId: string | null;
  readonly lockedRate: number | null;
  readonly lockedWeight: number;
  readonly serviceCharge: number;
  readonly oldGoldCoveredNet?: number;
  readonly oldGoldCoveredValue?: number;
}

/** C14b: the old gold of the preview; carried value and gain / loss only with inventory.cost.view. */
export interface SalesInvoicePreviewOldGold {
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly amount: number;
  readonly balanceFine: number;
  readonly carriedReleased: number | null;
  readonly gainLoss: number | null;
}

/** C14b: Σ fine weight of the invoice's items per metal. */
export interface SalesInvoiceMetalFine {
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
}

/** C14b: a customer's open old-gold balance at the branch (form/old-gold-balance); linkedFine = credited on receipts linked to the order. */
export interface SalesOldGoldBalance {
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly carriedValue: number | null;
  readonly linkedFine: number;
}

export interface SalesInvoicePreview {
  readonly date: string;
  readonly interState: boolean;
  readonly lines: readonly SalesInvoicePreviewLine[];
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
  readonly approvalReasons: readonly string[];
  readonly oldGold?: SalesInvoicePreviewOldGold | null;
  readonly metalFines?: readonly SalesInvoiceMetalFine[] | null;
}

/** The seller block of the tax invoice (the branch's GST registration). */
export interface SalesInvoiceSeller {
  readonly unitCode: string;
  readonly unitName: string;
  readonly gstin: string | null;
  readonly legalName: string | null;
  readonly tradeName: string | null;
  readonly stateCode: string | null;
  readonly stateName: string | null;
}

export interface SalesInvoicePrint {
  readonly invoice: SalesInvoice;
  readonly seller: SalesInvoiceSeller;
  readonly companyName: string;
}

/** C9b: the order PDF (sales.order.print). */
export interface SalesOrderPrint {
  readonly order: SalesOrder;
  readonly seller: SalesInvoiceSeller;
  readonly companyName: string;
}

/** C9b: the advance receipt PDF (sales.order.print). */
export interface SalesAdvancePrint {
  readonly order: SalesOrder;
  readonly advance: SalesOrderAdvance;
  readonly seller: SalesInvoiceSeller;
  readonly companyName: string;
}

/** C9b: an open AR advance of the customer in the Accounting Engine, and the sales order it was received on; C10b also an open credit note (Kind CreditNote). */
export interface SalesOpenAdvance {
  readonly number: string;
  readonly date: string | null;
  readonly unitId: string | null;
  readonly amount: number;
  readonly openAmount: number;
  readonly orderId: string | null;
  readonly orderNumber: string | null;
  readonly kind?: 'Advance' | 'CreditNote';
}

export interface SalesWalkIn {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

/** A piece for an invoice line: HUID and the category's HUID rule; no cost. */
export interface SalesInvoicePiece {
  readonly id: string;
  readonly tagNo: string;
  readonly categoryId: string;
  readonly categoryCode: string | null;
  readonly description: string | null;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly huid: string | null;
  readonly huidRequired: boolean;
  readonly status: string;
  readonly available: boolean;
}
