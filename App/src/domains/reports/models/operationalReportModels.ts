import type { PagedResult } from '@/shared/api/apiTypes';
import type { ReportMeta } from './reportModels';

/** Answer types of the operational reports (OperationalReports.md §2.1–§2.4; Phase 4 C12a). Every figure is computed by the server. */

/** Freshness of an operational report: the ledger fields plus the operational data state (OP-R7). */
export interface OperationalReportMeta extends ReportMeta {
  /** Time of the newest owner event applied to the operational projections. */
  readonly operationalDataAsOf: string | null;
  /** NotLoaded, Loading, Live, Rebuilding or Faulted (reports answer while Live or Rebuilding). */
  readonly operationalStatus: string;
}

export const SALES_DOCUMENT_TYPES = ['Invoice', 'Return'] as const;
export const PURCHASE_DOCUMENT_TYPES = ['Bill', 'Return'] as const;
export const PURCHASE_LINE_KINDS = ['Metal', 'Jewellery', 'Stone', 'Service'] as const;
export const ORDER_STATUSES = ['Confirmed', 'InProduction', 'Ready', 'CancelPending', 'Cancelled', 'PartlyInvoiced', 'Invoiced'] as const;
export const REGISTER_LEVELS = [{ value: 'document', label: 'Documents' }, { value: 'line', label: 'Lines' }] as const;
export const GST_GROUPS = [{ value: 'rate', label: 'Rate' }, { value: 'hsn', label: 'HSN and rate' }, { value: 'state', label: 'Place of supply and rate' }] as const;

// ---- Category totals (§2.9) -----------------------------------------------------------------------------------------

/** Sums of the lines of a category (returns negative); null = the report has no such figure. */
export interface CategoryFigures {
  readonly lines: number;
  readonly pieces: number | null;
  readonly grossWeight: number | null;
  readonly netWeight: number;
  readonly fineWeight: number | null;
  readonly taxable: number | null;
  readonly tax: number | null;
  readonly total: number | null;
}

export interface CategoryTotal {
  readonly id: string | null;
  readonly code: string;
  readonly name: string | null;
  readonly figures: CategoryFigures;
}

/** A main category with its subcategories; `id` null = the categories without a main category. */
export interface MainCategoryTotal {
  readonly id: string | null;
  readonly code: string | null;
  readonly name: string | null;
  readonly figures: CategoryFigures;
  readonly subcategories: readonly CategoryTotal[];
}

// ---- Sales register --------------------------------------------------------------------------------------------------

/** A posted sales invoice or return (returns negative). */
export interface SalesDocumentRow {
  readonly documentId: string;
  readonly date: string;
  readonly number: string;
  readonly type: string;
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly partyId: string | null;
  readonly partyName: string;
  readonly isWalkIn: boolean;
  readonly b2b: boolean;
  readonly interState: boolean;
  readonly stateCode: string | null;
  readonly orderNumber: string | null;
  readonly originalDocumentNumber: string | null;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly metalValue: number;
  readonly valueAddition: number;
  readonly making: number;
  readonly stones: number;
  readonly hallmarking: number;
  readonly discount: number;
  readonly serviceCharges: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly roundOff: number;
  readonly total: number;
  readonly tenderSummary: string | null;
}

/** A line of a posted sales document (returns negative). */
export interface SalesLineRow {
  readonly documentId: string;
  readonly date: string;
  readonly number: string;
  readonly type: string;
  readonly unitCode: string | null;
  readonly partyName: string;
  readonly lineNo: number;
  readonly lineKind: string;
  readonly tagNumber: string | null;
  readonly description: string;
  readonly categoryCode: string;
  readonly mainCategoryName: string | null;
  readonly purityCode: string | null;
  readonly hsnCode: string | null;
  readonly taxRatePercent: number;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly ratePerGram: number | null;
  readonly metalValue: number;
  readonly making: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly lineValue: number;
}

export interface SalesRegisterTotals {
  readonly documents: number;
  readonly lines: number;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly roundOff: number;
  readonly total: number;
  readonly tax: number;
}

export interface SalesRegister {
  readonly from: string;
  readonly to: string;
  readonly level: 'document' | 'line';
  readonly documents: PagedResult<SalesDocumentRow> | null;
  readonly lines: PagedResult<SalesLineRow> | null;
  readonly totals: SalesRegisterTotals;
  readonly categoryTotals: readonly MainCategoryTotal[];
  readonly meta: OperationalReportMeta;
}

// ---- Purchase register -----------------------------------------------------------------------------------------------

export interface PurchaseDocumentRow {
  readonly documentId: string;
  readonly date: string;
  readonly number: string;
  readonly type: string;
  readonly unitCode: string | null;
  readonly partyName: string;
  readonly supplierBillNo: string | null;
  readonly dueDate: string | null;
  readonly b2b: boolean;
  readonly interState: boolean;
  readonly taxTreatment: string;
  readonly originalDocumentNumber: string | null;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly tax: number;
  readonly roundOff: number;
  readonly total: number;
}

export interface PurchaseLineRow {
  readonly documentId: string;
  readonly date: string;
  readonly number: string;
  readonly type: string;
  readonly partyName: string;
  readonly supplierBillNo: string | null;
  readonly lineNo: number;
  readonly lineKind: string;
  readonly description: string;
  readonly categoryCode: string;
  readonly mainCategoryName: string | null;
  readonly hsnCode: string | null;
  readonly taxRatePercent: number | null;
  readonly grossWeight: number | null;
  readonly fineWeight: number | null;
  readonly amount: number;
  readonly tax: number;
}

export interface PurchaseRegisterTotals {
  readonly documents: number;
  readonly lines: number;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly taxable: number;
  readonly tax: number;
  readonly roundOff: number;
  readonly total: number;
}

export interface PurchaseRegister {
  readonly from: string;
  readonly to: string;
  readonly level: 'document' | 'line';
  readonly documents: PagedResult<PurchaseDocumentRow> | null;
  readonly lines: PagedResult<PurchaseLineRow> | null;
  readonly totals: PurchaseRegisterTotals;
  readonly categoryTotals: readonly MainCategoryTotal[];
  readonly meta: OperationalReportMeta;
}

// ---- GST summary -----------------------------------------------------------------------------------------------------

export interface GstSummaryRow {
  readonly section: string;
  readonly ratePercent: number;
  readonly hsnCode: string | null;
  readonly stateCode: string | null;
  readonly stateName: string | null;
  readonly b2b: boolean;
  readonly interState: boolean;
  readonly documents: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly tax: number;
}

export interface GstTotals {
  readonly documents: number;
  readonly taxable: number;
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
  readonly tax: number;
}

export interface GstSummary {
  readonly from: string;
  readonly to: string;
  readonly groupBy: 'rate' | 'hsn' | 'state';
  readonly output: readonly GstSummaryRow[];
  readonly input: readonly GstSummaryRow[];
  readonly notes: readonly GstSummaryRow[];
  readonly outputTotal: GstTotals;
  readonly inputTotal: GstTotals;
  readonly net: GstTotals;
  readonly meta: OperationalReportMeta;
}

// ---- Order book ------------------------------------------------------------------------------------------------------

export interface OrderRateLock {
  readonly purityCode: string;
  readonly ratePerGram: number;
  readonly lockedNetWeight: number;
  readonly invoicedWeight: number;
  readonly tolerancePercent: number;
}

export interface OrderBookRow {
  readonly orderId: string;
  readonly number: string;
  readonly orderType: string;
  readonly status: string;
  readonly unitCode: string | null;
  readonly partyName: string;
  readonly karigarName: string | null;
  readonly jobOrderNumber: string | null;
  readonly jobOrderStatus: string | null;
  readonly bookingDate: string;
  readonly promisedDate: string;
  readonly readyAt: string | null;
  readonly daysToPromise: number;
  readonly overdue: boolean;
  readonly daysOverdue: number;
  readonly rateOption: string;
  readonly rateLocks: readonly OrderRateLock[];
  readonly estNetWeight: number;
  readonly estTotal: number;
  readonly advanceHeld: number;
}

export interface OrderBook {
  readonly asOf: string;
  readonly statuses: readonly string[];
  readonly orders: PagedResult<OrderBookRow>;
  readonly totals: { readonly orders: number; readonly overdue: number; readonly advanceHeld: number; readonly estTotal: number };
  readonly categoryTotals: readonly MainCategoryTotal[];
  readonly meta: OperationalReportMeta;
}
