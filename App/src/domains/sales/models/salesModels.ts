/** Sales orders, advances and the price engine (SalesOrders.md, Phase 4 C8a / C8b): API shapes of the Sales service. */

export const SalesPermissions = {
  view: 'sales.order.view',
  create: 'sales.order.create',
  edit: 'sales.order.edit',
  confirm: 'sales.order.confirm',
  export: 'sales.order.export',
  overridePricing: 'sales.order.override-pricing',
  cancel: 'sales.order.cancel',
  advance: 'sales.order.advance',
  print: 'sales.order.print',
} as const;

/** Owner type of design photos in the Document service (one owner per order line). */
export const ORDER_LINE_OWNER = 'sales.order-line';

export type SalesOrderStatus = 'Draft' | 'Confirmed' | 'InProduction' | 'Ready' | 'PartlyInvoiced' | 'Invoiced' | 'CancelPending' | 'Cancelled';
export type SalesOrderType = 'Custom' | 'StockReservation' | 'Repair';
export type RateOption = 'Fixed' | 'Unfixed' | 'NotApplicable';

export const ORDER_STATUSES: readonly SalesOrderStatus[] = ['Draft', 'Confirmed', 'InProduction', 'Ready', 'PartlyInvoiced', 'Invoiced', 'CancelPending', 'Cancelled'];
/** C9b: orders whose remaining lines can be invoiced. */
export const INVOICEABLE_STATUSES: readonly SalesOrderStatus[] = ['InProduction', 'Ready', 'PartlyInvoiced'];
export const ORDER_TYPES: readonly SalesOrderType[] = ['Custom', 'StockReservation', 'Repair'];
export const RATE_OPTIONS: readonly RateOption[] = ['Fixed', 'Unfixed'];

export const STATUS_LABELS: Readonly<Record<SalesOrderStatus, string>> = {
  Draft: 'Draft', Confirmed: 'Confirmed', InProduction: 'In production', Ready: 'Ready', PartlyInvoiced: 'Partly invoiced', Invoiced: 'Invoiced',
  CancelPending: 'Cancel pending', Cancelled: 'Cancelled',
};
export const STATUS_COLORS: Readonly<Record<SalesOrderStatus, string>> = {
  Draft: 'default', Confirmed: 'blue', InProduction: 'gold', Ready: 'green', PartlyInvoiced: 'cyan', Invoiced: 'purple', CancelPending: 'orange', Cancelled: 'default',
};
export const TYPE_LABELS: Readonly<Record<SalesOrderType, string>> = { Custom: 'Custom order', StockReservation: 'Stock reservation', Repair: 'Repair' };
export const RATE_LABELS: Readonly<Record<RateOption, string>> = { Fixed: 'Rate-Fixed', Unfixed: 'Unfixed', NotApplicable: 'Not applicable' };

/** How an advance is paid: cash goes to a cash account, the other modes to a bank account of the branch. */
export type AdvanceMode = 'Cash' | 'Card' | 'Upi' | 'BankTransfer' | 'Cheque';
export const ADVANCE_MODES: readonly AdvanceMode[] = ['Cash', 'Card', 'Upi', 'BankTransfer', 'Cheque'];
export const MODE_LABELS: Readonly<Record<AdvanceMode, string>> = { Cash: 'Cash', Card: 'Card', Upi: 'UPI', BankTransfer: 'Bank transfer', Cheque: 'Cheque' };
/** The accounts a mode may use (the server checks the same rule). */
export const accountKindOf = (mode: AdvanceMode | null | undefined) => (mode === 'Cash' ? 'Cash' : 'Bank');

export type JobOrderStatus = 'NotRequired' | 'Pending' | 'Created' | 'Open' | 'Completed' | 'Cancelled' | 'Failed';
export const JOB_ORDER_LABELS: Readonly<Record<JobOrderStatus, string>> = {
  NotRequired: 'Not required', Pending: 'Being created', Created: 'Draft job order', Open: 'In production', Completed: 'Completed', Cancelled: 'Cancelled', Failed: 'Not created',
};
export const JOB_ORDER_COLORS: Readonly<Record<JobOrderStatus, string>> = {
  NotRequired: 'default', Pending: 'processing', Created: 'blue', Open: 'gold', Completed: 'green', Cancelled: 'default', Failed: 'red',
};

export type AccountingStatus = 'NotRequired' | 'Pending' | 'Posted' | 'Failed';
export const ACCOUNTING_COLORS: Readonly<Record<AccountingStatus, string>> = { NotRequired: 'default', Pending: 'processing', Posted: 'green', Failed: 'red' };

export interface SalesOrderLine {
  readonly id: string;
  readonly lineNo: number;
  readonly description: string;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly categoryKind: string;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly estGrossWeight: number | null;
  readonly estNetWeight: number | null;
  readonly estFineWeight: number | null;
  readonly pieces: number;
  readonly makingBasis: string | null;
  readonly makingValue: number | null;
  readonly defaultMakingValue: number | null;
  readonly wastagePercent: number | null;
  readonly defaultWastagePercent: number | null;
  readonly hallmarkCharge: number;
  readonly stoneDetails: string | null;
  readonly estStoneValue: number;
  readonly serviceCharge: number | null;
  readonly customerPiece: string | null;
  readonly designRef: string | null;
  readonly taxCode: string | null;
  readonly ratePerGram: number | null;
  readonly estMetalValue: number;
  readonly estValueAddition: number;
  readonly estMaking: number;
  readonly estHallmarking: number;
  readonly estLineValue: number;
  readonly estTax: number;
  readonly pricingOverridden: boolean;
  readonly photoCount: number;
  readonly pieceId: string | null;
  readonly tagNo: string | null;
  /** C9b: the posted invoice that sold the line. */
  readonly invoicedInvoiceId?: string | null;
  readonly invoicedAt?: string | null;
}

export interface SalesOrderRateLock {
  readonly purityId: string;
  readonly purityCode: string | null;
  readonly lockId: string;
  readonly ratePerGram: number;
  readonly lockedAt: string;
  readonly estNetWeight: number;
  readonly lockedNetWeight: number;
  readonly tolerancePercent: number;
  /** C9b: locked weight consumed by posted invoices. */
  readonly invoicedWeight?: number;
}

/** A booking advance (AR/…): one receipt, posted by the Accounting Engine as an Advance of the customer. */
export interface SalesOrderAdvance {
  readonly id: string;
  readonly number: string;
  readonly advanceDate: string;
  readonly mode: AdvanceMode;
  readonly bankAccountId: string;
  readonly bankAccountName: string;
  readonly amount: number;
  readonly reference: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  /** C9b: the part adjusted on invoices. */
  readonly adjustedAmount?: number;
}

export interface SalesOrder {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesOrderStatus;
  readonly orderType: SalesOrderType;
  readonly rateOption: RateOption;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly customerGstin: string | null;
  readonly customerStateCode: string | null;
  readonly bookingDate: string;
  readonly promisedDate: string;
  readonly karigarId: string | null;
  readonly karigarName: string | null;
  readonly karigarCode: string | null;
  readonly estTaxable: number;
  readonly estTax: number;
  readonly estTotal: number;
  readonly suggestedAdvance: number;
  readonly interState: boolean;
  readonly note: string | null;
  readonly confirmedAt: string | null;
  readonly confirmedBy: string | null;
  readonly readyAt: string | null;
  readonly readyBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly cancelReason: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly SalesOrderLine[];
  readonly rateLocks: readonly SalesOrderRateLock[];
  readonly advanceHeld: number;
  readonly advances: readonly SalesOrderAdvance[];
  readonly jobOrderStatus: JobOrderStatus;
  readonly jobOrderId: string | null;
  readonly jobOrderNumber: string | null;
  readonly jobOrderMessage: string | null;
  readonly refundAmount: number;
  readonly forfeitAmount: number;
  readonly refundMode: AdvanceMode | null;
  readonly refundBankAccountName: string | null;
  readonly previousStatus: SalesOrderStatus | null;
  readonly rejectionReason: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
}

export interface SalesOrderSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SalesOrderStatus;
  readonly orderType: SalesOrderType;
  readonly rateOption: RateOption;
  readonly unitName: string | null;
  readonly customerName: string;
  readonly customerCode: string;
  readonly karigarName: string | null;
  readonly bookingDate: string;
  readonly promisedDate: string;
  readonly lineCount: number;
  readonly estNetWeight: number;
  readonly estTotal: number;
  readonly suggestedAdvance: number;
  readonly lockedRatePerGram: number | null;
  readonly createdAt: string;
  readonly advanceHeld: number;
  readonly jobOrderStatus: JobOrderStatus;
  readonly jobOrderNumber: string | null;
}

export interface SalesOrderLineInput {
  readonly id: string | null;
  readonly description: string | null;
  readonly categoryId: string | null;
  readonly purityId: string | null;
  readonly estGrossWeight: number | null;
  readonly estNetWeight: number | null;
  readonly pieces: number | null;
  readonly makingValue: number | null;
  readonly wastagePercent: number | null;
  readonly stoneDetails: string | null;
  readonly estStoneValue: number | null;
  readonly serviceCharge: number | null;
  readonly customerPiece: string | null;
  readonly designRef: string | null;
  /** Stock reservation: the tag of a piece in stock (category, karat and weights come from the piece). */
  readonly tagNo: string | null;
}

/** An advance received at confirmation or later. */
export interface SalesAdvanceInput {
  readonly amount: number | null;
  readonly mode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly reference: string | null;
}

/** Cancellation of an order; with an advance held, refund + forfeit equal it and the refund names its mode and account. */
export interface SalesCancelInput {
  readonly reason: string | null;
  readonly refundAmount: number | null;
  readonly forfeitAmount: number | null;
  readonly refundMode: AdvanceMode | null;
  readonly refundBankAccountId: string | null;
}

/** A bank or cash account of the branch (number masked). */
export interface SalesBankAccount {
  readonly id: string;
  readonly name: string;
  readonly kind: 'Bank' | 'Cash';
  readonly maskedNumber: string | null;
}

/** A tagged piece of the branch for a stock reservation line. */
export interface SalesPiece {
  readonly id: string;
  readonly tagNo: string;
  readonly categoryId: string;
  readonly categoryCode: string | null;
  readonly description: string | null;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly status: string;
  readonly available: boolean;
}

export interface SalesOrderInput {
  readonly unitId: string | null;
  readonly customerId: string | null;
  readonly orderType: SalesOrderType;
  readonly bookingDate: string | null;
  readonly promisedDate: string | null;
  readonly karigarId: string | null;
  readonly rateOption: RateOption | null;
  readonly note: string | null;
  readonly lines: readonly SalesOrderLineInput[];
}

export interface PriceLine {
  readonly lineNo: number;
  readonly description: string;
  readonly fineWeight: number;
  readonly ratePerGram: number | null;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly lineValue: number;
  readonly taxCode: string | null;
}

export interface PricePreview {
  readonly date: string;
  readonly interState: boolean;
  readonly ratesLocked: boolean;
  readonly lines: readonly PriceLine[];
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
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
  readonly suggestedAdvance: number;
}

export interface PricePreviewRequest {
  readonly unitId: string | null;
  readonly customerId: string | null;
  readonly date: string | null;
  readonly orderId: string | null;
  readonly lines: readonly SalesOrderLineInput[];
}

export interface BranchOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

export interface SalesCategoryOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: string;
  readonly metalId: string | null;
  readonly purityId: string | null;
  readonly makingBasis: string;
  readonly makingValue: number;
  readonly wastagePercent: number;
  readonly hallmarkCharge: number;
  readonly mainCategoryName: string | null;
}

export interface SalesPurityOption {
  readonly id: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly code: string;
  readonly name: string;
  readonly purityPercent: number;
}

export interface SalesFormOptions {
  readonly branches: readonly BranchOption[];
  readonly categories: readonly SalesCategoryOption[];
  readonly purities: readonly SalesPurityOption[];
  readonly today: string;
  readonly suggestedAdvancePercent: number;
  readonly rateLockTolerancePercent: number;
  readonly canOverridePricing: boolean;
  /** C9 invoices: sales.invoice.override-rate / sales.invoice.discount and the company's limits (beyond them the posting needs approval). */
  readonly canOverrideRate?: boolean;
  readonly canDiscount?: boolean;
  readonly maxDiscountPercent?: number;
  readonly rateOverrideTolerancePercent?: number;
  readonly roundOff?: boolean;
  /** C9b: sales.invoice.credit (credit sales to named customers). */
  readonly canCredit?: boolean;
}

export interface SalesPartyOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly stateCode: string | null;
}

export interface SalesRate {
  readonly purityId: string;
  readonly purityCode: string;
  readonly ratePerGram: number | null;
  readonly rateDate: string | null;
}

/** Weight with three decimals (12.500 g). */
export const formatWeight = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `${value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 })} g`);

/** Money with two decimals and Indian grouping (₹1,23,456.00). */
export const formatMoney = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);

/** Making charge with its basis (₹650/g, ₹2,500 per piece, 12% of metal). */
export function formatMaking(basis: string | null, value: number | null): string {
  if (value === null) return '—';
  if (basis === 'PercentOfMetal') return `${value}% of metal`;
  if (basis === 'Fixed') return `${formatMoney(value)} per piece`;
  return `${formatMoney(value)}/g`;
}
