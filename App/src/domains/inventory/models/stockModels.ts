/**
 * Stock management (StockManagement.md §1.2–§1.11): the API shapes of the Inventory service's stock endpoints. Weights,
 * fine weights, values and melt loss always come from the server (lists, details and the preview endpoints); the browser
 * never computes them. Cost fields are null for users without inventory.cost.view.
 */

/** Permission keys of the stock screens. UI hints only; the API enforces them. */
export const StockPermissions = {
  view: 'inventory.stock.view',
  export: 'inventory.stock.export',
  receiptCreate: 'inventory.receipt.create',
  tagCreate: 'inventory.tag.create',
  tagPrint: 'inventory.tag.print',
  transferCreate: 'inventory.transfer.create',
  transferReceive: 'inventory.transfer.receive',
  adjustmentCreate: 'inventory.adjustment.create',
  adjustmentPost: 'inventory.adjustment.post',
  meltCreate: 'inventory.melt.create',
  meltPost: 'inventory.melt.post',
  countManage: 'inventory.count.manage',
  costView: 'inventory.cost.view',
} as const;

export type StockDocumentType = 'Receipt' | 'Tagging' | 'Transfer' | 'Adjustment' | 'Melt' | 'Count';

/** Document types a movement may come from: the screens' types and the documents Purchasing creates (no screen of their own): the purchase return (C6b) and the karigar issue, return and receipt (C7a) and the fine-gold settlement (C7b). */
export type MovementDocumentType = StockDocumentType | 'PurchaseReturn' | 'KarigarIssue' | 'KarigarReturn' | 'KarigarReceipt' | 'MetalSettlement';
export type LineDirection = 'In' | 'Out';
export type LineKind = 'Piece' | 'Lot';

export interface StockPiece {
  readonly id: string;
  readonly unitId: string;
  readonly tagNo: string;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly designId: string | null;
  readonly designCode: string | null;
  readonly description: string;
  readonly metalCode: string;
  readonly purityId: string;
  readonly purityCode: string;
  readonly purityPercent: number;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly stoneDetails: string | null;
  readonly huid: string | null;
  readonly hallmarkedOn: string | null;
  readonly huidRequired: boolean;
  readonly locationId: string;
  readonly locationName: string;
  readonly status: string;
  readonly costMetal: number | null;
  readonly costMaking: number | null;
  readonly costStone: number | null;
  readonly costHallmark: number | null;
  readonly costTotal: number | null;
  readonly sourceDocumentId: string;
  readonly createdAt: string;
  readonly rowVersion: number;
}

export interface StockLot {
  readonly id: string;
  readonly unitId: string;
  readonly lotNo: string;
  readonly categoryCode: string;
  readonly purityCode: string;
  readonly purityPercent: number;
  readonly valuation: 'Specific' | 'Average';
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly openGrossWeight: number;
  readonly openFineWeight: number;
  readonly costReceived: number | null;
  readonly openCost: number | null;
  readonly locationId: string;
  readonly locationName: string;
  readonly status: 'Open' | 'Closed';
  readonly createdAt: string;
}

export interface StockMovement {
  readonly id: string;
  readonly documentType: MovementDocumentType;
  readonly documentNumber: string;
  readonly movementType: string;
  readonly fromLocationName: string | null;
  readonly toLocationName: string | null;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly costValue: number | null;
  readonly businessDate: string;
  readonly occurredAt: string;
  readonly createdBy: string;
}

export interface StockReservation {
  readonly ownerType: string;
  readonly ownerId: string;
  readonly reservedAt: string;
  readonly expiresAt: string | null;
}

export interface StockPieceDetail {
  readonly piece: StockPiece;
  readonly history: readonly StockMovement[];
  readonly reservation: StockReservation | null;
}

export interface StockSummaryRow {
  readonly unitId: string;
  readonly locationId: string;
  readonly locationName: string;
  readonly categoryCode: string;
  readonly purityCode: string;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

export interface StockPool {
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly value: number | null;
  readonly averageRatePerFineGram: number | null;
}

export interface StockLabel {
  readonly tagNo: string;
  readonly description: string;
  readonly categoryCode: string;
  readonly purityCode: string;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly huid: string | null;
  readonly designCode: string | null;
}

/** A master offered by the line grids: metals, purities (parent = metal), categories (kind, HUID flag), locations (type). */
export interface StockOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly parentId: string | null;
  readonly kind: string | null;
  readonly percent: number | null;
  readonly flag: boolean;
  /** Categories only. */
  readonly mainCategoryName?: string | null;
}

export interface StockFormOptions {
  readonly metals: readonly StockOption[];
  readonly purities: readonly StockOption[];
  readonly categories: readonly StockOption[];
  readonly locations: readonly StockOption[];
  readonly canSeeCost: boolean;
}

export interface StockLineInput {
  readonly kind?: LineKind | null;
  readonly direction: LineDirection;
  readonly pieceId?: string | null;
  readonly tagNo?: string | null;
  readonly lotId?: string | null;
  readonly categoryId?: string | null;
  readonly designId?: string | null;
  readonly purityId?: string | null;
  readonly description?: string | null;
  readonly stoneDetails?: string | null;
  readonly purityPercent?: number | null;
  readonly grossWeight?: number | null;
  readonly stoneWeight?: number | null;
  readonly huid?: string | null;
  readonly costMetal?: number | null;
  readonly costMaking?: number | null;
  readonly costStone?: number | null;
  readonly costHallmark?: number | null;
  readonly costValue?: number | null;
  readonly locationId?: string | null;
}

export interface StockDocumentInput {
  readonly unitId: string;
  readonly documentDate: string | null;
  readonly reason: string | null;
  readonly note: string | null;
  readonly targetLocationId: string | null;
  readonly sourceLocationId: string | null;
  readonly sourceLotId: string | null;
  readonly lines: readonly StockLineInput[];
}

export interface StockDocumentLine extends StockLineInput {
  readonly lineNo: number;
  readonly lotNo: string | null;
  readonly categoryCode: string | null;
  readonly purityCode: string | null;
  readonly netWeight: number | null;
  readonly fineWeight: number | null;
  readonly countedGrossWeight: number | null;
  readonly countedFound: boolean | null;
  readonly locationName: string | null;
}

export interface StockAccounting {
  readonly eventCode: string;
  readonly status: 'Pending' | 'Posted' | 'Failed';
  readonly journalId: string | null;
  readonly journalNumber: string | null;
  readonly reasonCode: string | null;
  readonly message: string | null;
}

export interface StockDocument {
  readonly id: string;
  readonly documentType: StockDocumentType;
  readonly number: string | null;
  readonly draftRef: string;
  readonly documentDate: string;
  readonly status: string;
  readonly unitId: string;
  readonly unitName: string;
  readonly reason: string | null;
  readonly note: string | null;
  readonly targetUnitId: string | null;
  readonly targetLocationId: string | null;
  readonly targetLocationName: string | null;
  readonly sourceLocationId: string | null;
  readonly sourceLocationName: string | null;
  readonly sourceLotId: string | null;
  readonly sourceCountId: string | null;
  readonly totalValue: number | null;
  readonly approvedBy: string | null;
  readonly postedBy: string | null;
  readonly postedAt: string | null;
  readonly receivedBy: string | null;
  readonly rejectionReason: string | null;
  readonly accountingStatus: 'NotRequired' | 'Pending' | 'Posted' | 'Failed';
  readonly accounting: readonly StockAccounting[];
  readonly lines: readonly StockDocumentLine[];
  readonly createdBy: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
}

export interface StockDocumentSummary {
  readonly id: string;
  readonly documentType: StockDocumentType;
  readonly number: string | null;
  readonly draftRef: string;
  readonly documentDate: string;
  readonly status: string;
  readonly unitId: string;
  readonly targetUnitId: string | null;
  readonly lineCount: number;
  readonly totalValue: number | null;
  readonly accountingStatus: StockDocument['accountingStatus'];
  readonly createdBy: string | null;
  readonly createdAt: string;
}

export interface StockPreviewLine {
  readonly lineNo: number;
  readonly direction: LineDirection;
  readonly kind: LineKind;
  readonly code: string | null;
  readonly categoryCode: string;
  readonly grossWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

export interface MeltOutcome {
  readonly inputFine: number;
  readonly outputFine: number;
  readonly lossFine: number;
  readonly inputValue: number | null;
  readonly lossValue: number | null;
  readonly outputValue: number | null;
}

export interface StockPreview {
  readonly lines: readonly StockPreviewLine[];
  readonly totalValue: number | null;
  readonly melt: MeltOutcome | null;
}

export interface CountScanResult {
  readonly result: 'Found' | 'Misplaced' | 'Unknown';
  readonly tagNo: string;
  readonly message: string | null;
}

export interface CountCloseResult {
  readonly count: StockDocument;
  readonly adjustmentId: string | null;
  readonly missing: readonly string[];
  readonly misplaced: readonly string[];
  readonly lotVariances: number;
}

/** Status colours of documents, pieces and lots (Ant Design tag presets). */
export const STATUS_COLORS: Readonly<Record<string, string>> = {
  Draft: 'default', Open: 'blue', Submitted: 'gold', Approved: 'cyan', Posted: 'green', Dispatched: 'purple', Received: 'green', Closed: 'default',
  Rejected: 'red', Cancelled: 'default', InStock: 'green', Reserved: 'gold', InTransit: 'purple', Sold: 'default', Melted: 'volcano',
  WrittenOff: 'red', Pending: 'gold', Failed: 'red', NotRequired: 'default', ReturnedToSupplier: 'magenta',
};

export const PIECE_STATUSES = ['InStock', 'Reserved', 'InTransit', 'Sold', 'Melted', 'WrittenOff', 'ReturnedToSupplier'] as const;

/** Status labels where the code is not readable as it is (C6b: pieces returned with a purchase return). */
export const STATUS_LABELS: Readonly<Record<string, string>> = { ReturnedToSupplier: 'Returned to supplier' };
export const DOCUMENT_STATUSES = ['Draft', 'Open', 'Submitted', 'Posted', 'Dispatched', 'Received', 'Closed', 'Rejected', 'Cancelled'] as const;

/** Weight in grams with three decimals (12.345 g). */
export const formatWeight = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `${value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 })} g`);

/** Money with two decimals and Indian grouping; '—' when hidden (no inventory.cost.view) or empty. */
export const formatMoney = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);
