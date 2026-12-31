import type { PagedResult } from '@/shared/api/apiTypes';
import type { OperationalReportMeta } from './operationalReportModels';

/** Answer types of the stock, karigar and board-rate reports (OperationalReports.md §2.5–§2.8; Phase 4 C12b). Every figure is computed by the server. */

/** Value columns are null without inventory.cost.view (`meta.costHidden`). */
export interface StockReportMeta extends OperationalReportMeta {
  readonly costHidden: boolean;
}

export const STOCK_GROUPS = [
  { value: 'branch', label: 'Branch' }, { value: 'location', label: 'Location' }, { value: 'mainCategory', label: 'Main category' },
  { value: 'category', label: 'Subcategory' }, { value: 'purity', label: 'Purity' },
] as const;

// ---- Stock summary ---------------------------------------------------------------------------------------------------

export interface StockSummaryRow {
  readonly unitId: string | null;
  readonly unitCode: string | null;
  readonly locationId: string | null;
  readonly locationCode: string | null;
  readonly locationName: string | null;
  readonly categoryId: string | null;
  readonly categoryCode: string | null;
  readonly categoryName: string | null;
  readonly mainCategoryId: string | null;
  /** Given when the rows are grouped by main category or by category. */
  readonly mainCategoryName: string | null;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

export interface StockSummaryTotal {
  readonly id: string | null;
  readonly label: string;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

export interface StockSummary {
  readonly asOf: string;
  readonly groupBy: readonly string[];
  readonly rows: readonly StockSummaryRow[];
  readonly subtotals: readonly StockSummaryTotal[];
  readonly total: StockSummaryTotal;
  readonly meta: StockReportMeta;
}

// ---- Stock ledger ----------------------------------------------------------------------------------------------------

export interface StockBalance {
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

/** One leg of a movement into (+1) or out of (−1) the selection, with the running balance after it. */
export interface StockLedgerRow {
  readonly movementId: string;
  readonly date: string;
  readonly occurredAt: string;
  readonly documentId: string;
  readonly documentType: string;
  readonly documentNumber: string;
  readonly lineNo: number;
  readonly movementType: string;
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly tagNumber: string | null;
  readonly lotNumber: string | null;
  readonly categoryId: string;
  readonly categoryCode: string | null;
  readonly mainCategoryName: string | null;
  readonly purityId: string;
  readonly purityCode: string | null;
  readonly fromLocationId: string | null;
  readonly fromLocationCode: string | null;
  readonly toLocationId: string | null;
  readonly toLocationCode: string | null;
  readonly direction: number;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
  readonly runningPieces: number;
  readonly runningGross: number;
  readonly runningNet: number;
  readonly runningFine: number;
  readonly runningValue: number | null;
}

export interface StockLedger {
  readonly from: string;
  readonly to: string;
  readonly opening: StockBalance;
  readonly rows: PagedResult<StockLedgerRow>;
  readonly closing: StockBalance;
  readonly meta: StockReportMeta;
}

// ---- Karigar metal ---------------------------------------------------------------------------------------------------

export interface KarigarMetalRow {
  readonly partyId: string;
  readonly partyCode: string | null;
  readonly partyName: string | null;
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly fineBalance: number;
  /** Dr = metal with the karigar, Cr = metal owed to the karigar. */
  readonly side: string;
  readonly owedFine: number;
  readonly owedValue: number;
  readonly buckets: readonly number[];
  readonly oldestOpenIssue: string | null;
  readonly oldestOpenDays: number | null;
}

export interface KarigarMetalTotal {
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly fineBalance: number;
  readonly drBalance: number;
  readonly owedFine: number;
  readonly owedValue: number;
  readonly buckets: readonly number[];
  readonly oldestOpenDays: number | null;
}

export interface KarigarMetal {
  readonly asOf: string;
  readonly bucketLabels: readonly string[];
  readonly rows: readonly KarigarMetalRow[];
  readonly totals: readonly KarigarMetalTotal[];
  readonly meta: OperationalReportMeta;
}

export interface KarigarEntry {
  readonly entryId: string;
  readonly date: string;
  readonly documentType: string;
  readonly documentId: string;
  readonly documentNumber: string;
  readonly unitId: string;
  readonly unitCode: string | null;
  readonly debit: number;
  readonly credit: number;
  readonly balance: number;
  readonly owedValueChange: number;
}

export interface KarigarMetalLedger {
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly opening: number;
  readonly entries: readonly KarigarEntry[];
  readonly closing: number;
}

export interface KarigarEntries {
  readonly partyId: string;
  readonly partyCode: string | null;
  readonly partyName: string | null;
  readonly from: string;
  readonly to: string;
  readonly metals: readonly KarigarMetalLedger[];
  readonly meta: OperationalReportMeta;
}

// ---- Board-rate history ----------------------------------------------------------------------------------------------

export interface BoardRateDay {
  readonly date: string;
  readonly rate: number | null;
  /** No rate was entered that day: the previous day's rate is carried. */
  readonly carried: boolean;
}

export interface BoardRateSeries {
  readonly purityId: string;
  readonly purityCode: string;
  readonly isBasis: boolean;
  readonly days: readonly BoardRateDay[];
  readonly min: number | null;
  readonly max: number | null;
  readonly first: number | null;
  readonly last: number | null;
}

export interface BoardRateChange {
  readonly rateId: string;
  readonly purityId: string;
  readonly purityCode: string;
  readonly rateDate: string;
  readonly effectiveAt: string;
  readonly ratePerGram: number;
  readonly source: string;
  readonly approvedBy: string | null;
}

export interface BoardRateHistory {
  readonly from: string;
  readonly to: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly series: readonly BoardRateSeries[];
  readonly changes: readonly BoardRateChange[];
  readonly meta: OperationalReportMeta;
}
