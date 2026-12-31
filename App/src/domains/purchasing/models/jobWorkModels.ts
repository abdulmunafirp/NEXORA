/** Karigar job work (KarigarJobWork.md, Phase 4 C7a): API shapes of the Purchasing service. */
import type { BranchOption, PurityOption } from './purchasingModels';
import type { ReturnStockStatus } from './returnModels';

export const JobWorkPermissions = {
  view: 'purchasing.jobwork.view',
  create: 'purchasing.jobwork.create',
  issue: 'purchasing.jobwork.issue',
  receive: 'purchasing.jobwork.receive',
  export: 'purchasing.jobwork.export',
  metalView: 'purchasing.metal.view',
  metalExport: 'purchasing.metal.export',
  metalSettle: 'purchasing.metal.settle',
} as const;

export type JobOrderStatus = 'Draft' | 'Open' | 'Completed' | 'Cancelled';
export type JobWorkDocumentStatus = 'Draft' | 'Posted' | 'Cancelled';
export type MetalDocumentKind = 'Issue' | 'Return';

export const JOB_ORDER_STATUSES: readonly JobOrderStatus[] = ['Draft', 'Open', 'Completed', 'Cancelled'];
export const JOB_WORK_DOCUMENT_STATUSES: readonly JobWorkDocumentStatus[] = ['Draft', 'Posted', 'Cancelled'];
export const METAL_DOCUMENT_KINDS: readonly MetalDocumentKind[] = ['Issue', 'Return'];

export const KIND_LABELS: Readonly<Record<MetalDocumentKind, string>> = { Issue: 'Metal issue', Return: 'Metal return' };

/** Ledger document types (§1.5). */
export const LEDGER_TYPE_LABELS: Readonly<Record<string, string>> = {
  MetalIssue: 'Metal issue', MetalReturn: 'Metal return', JobReceipt: 'Job receipt', MetalSettlement: 'Settlement',
};

export interface JobOrderLine {
  readonly id: string;
  readonly lineNo: number;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly metalId: string;
  readonly purityId: string;
  readonly purityPercent: number;
  readonly description: string;
  readonly stoneDetails: string | null;
  readonly piecesOrdered: number;
  readonly piecesReceived: number;
  readonly piecesOpen: number;
  readonly estGrossWeight: number | null;
  readonly estNetWeight: number | null;
  readonly wastagePercent: number;
  readonly makingPerGram: number;
}

export interface JobOrderDocument {
  readonly id: string;
  readonly documentType: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: string;
  readonly date: string;
  readonly fineWeight: number;
  readonly stockStatus: string;
}

export interface JobOrder {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobOrderStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly orderDate: string;
  readonly promisedDate: string | null;
  readonly yearId: string;
  readonly note: string | null;
  readonly confirmedAt: string | null;
  readonly confirmedBy: string | null;
  readonly completedAt: string | null;
  readonly completedBy: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly JobOrderLine[];
  readonly documents: readonly JobOrderDocument[];
}

export interface JobOrderSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobOrderStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly orderDate: string;
  readonly promisedDate: string | null;
  readonly lineCount: number;
  readonly piecesOrdered: number;
  readonly piecesReceived: number;
  readonly createdAt: string;
}

export interface JobOrderLineInput {
  readonly categoryId: string | null;
  readonly purityId: string | null;
  readonly description: string | null;
  readonly piecesOrdered: number | null;
  readonly estGrossWeight: number | null;
  readonly estNetWeight: number | null;
  readonly wastagePercent: number | null;
  readonly makingPerGram: number | null;
  readonly stoneDetails: string | null;
}

export interface JobOrderInput {
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly orderDate: string | null;
  readonly promisedDate: string | null;
  readonly note: string | null;
  readonly lines: readonly JobOrderLineInput[];
}

export interface MetalLine {
  readonly id: string;
  readonly lineNo: number;
  readonly lotId: string | null;
  readonly lotNumber: string | null;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly purityId: string;
  readonly purityPercent: number;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly locationId: string | null;
  readonly stockValue: number | null;
}

export interface MetalDocument {
  readonly id: string;
  readonly kind: MetalDocumentKind;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobWorkDocumentStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly jobOrderId: string | null;
  readonly jobOrderNumber: string | null;
  readonly documentDate: string;
  readonly metalId: string;
  readonly totalFineWeight: number;
  readonly stockValue: number | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly note: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly MetalLine[];
}

export interface MetalDocumentSummary {
  readonly id: string;
  readonly kind: MetalDocumentKind;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobWorkDocumentStatus;
  readonly unitName: string | null;
  readonly partyName: string;
  readonly partyCode: string;
  readonly jobOrderNumber: string | null;
  readonly documentDate: string;
  readonly totalFineWeight: number;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
}

export interface MetalLineInput {
  readonly lotId: string | null;
  readonly categoryId: string | null;
  readonly purityId: string | null;
  readonly purityPercent: number | null;
  readonly grossWeight: number | null;
  readonly locationId: string | null;
}

export interface MetalDocumentInput {
  readonly kind: MetalDocumentKind;
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly documentDate: string | null;
  readonly jobOrderId: string | null;
  readonly note: string | null;
  readonly lines: readonly MetalLineInput[];
}

export interface MetalPreview {
  readonly kind: MetalDocumentKind;
  readonly metalCode: string | null;
  readonly documentDate: string;
  readonly yearCode: string;
  readonly periodOpen: boolean;
  readonly totalFineWeight: number;
  readonly balanceBefore: number;
  readonly balanceAfter: number;
  readonly lines: readonly { readonly lineNo: number; readonly lotNumber: string | null; readonly categoryCode: string; readonly purityPercent: number; readonly grossWeight: number; readonly fineWeight: number }[];
}

export interface ReceiptPiece {
  readonly id: string;
  readonly lineNo: number;
  readonly jobOrderLineId: string;
  readonly categoryCode: string;
  readonly purityPercent: number;
  readonly description: string;
  readonly stoneDetails: string | null;
  readonly grossWeight: number;
  readonly stoneWeight: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly allowanceWeight: number;
  readonly consumedWeight: number;
  readonly wastagePercent: number;
  readonly makingPerGram: number;
  readonly huid: string | null;
  readonly stoneValue: number;
  readonly hallmarkCharge: number;
  readonly makingAmount: number;
  readonly owedValue: number;
  readonly tagNo: string | null;
  readonly costValue: number | null;
}

export interface JobReceipt {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobWorkDocumentStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly jobOrderId: string;
  readonly jobOrderNumber: string;
  readonly receiptDate: string;
  readonly karigarRef: string | null;
  readonly locationId: string;
  readonly netFineWeight: number;
  readonly allowanceWeight: number;
  readonly consumedWeight: number;
  readonly fromBalanceWeight: number;
  readonly owedWeight: number;
  readonly boardRate: number | null;
  readonly basisPurityPercent: number | null;
  readonly owedValue: number;
  readonly makingAmount: number;
  readonly stoneAmount: number;
  readonly hallmarkAmount: number;
  readonly consumedValue: number | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly note: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
  readonly pieces: readonly ReceiptPiece[];
}

export interface JobReceiptSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: JobWorkDocumentStatus;
  readonly unitName: string | null;
  readonly partyName: string;
  readonly partyCode: string;
  readonly jobOrderNumber: string;
  readonly receiptDate: string;
  readonly pieceCount: number;
  readonly consumedWeight: number;
  readonly owedWeight: number;
  readonly owedValue: number;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
}

export interface ReceiptPieceInput {
  readonly jobOrderLineId: string | null;
  readonly description: string | null;
  readonly grossWeight: number | null;
  readonly stoneWeight: number | null;
  readonly stoneDetails: string | null;
  readonly stoneValue: number | null;
  readonly hallmarkCharge: number | null;
  readonly huid: string | null;
}

export interface JobReceiptInput {
  readonly jobOrderId: string | null;
  readonly receiptDate: string | null;
  readonly locationId: string | null;
  readonly karigarRef: string | null;
  readonly note: string | null;
  readonly pieces: readonly ReceiptPieceInput[];
}

export interface ReceiptPreview {
  readonly jobOrderNumber: string;
  readonly yearCode: string;
  readonly periodOpen: boolean;
  readonly balanceBefore: number;
  readonly netFineWeight: number;
  readonly allowanceWeight: number;
  readonly consumedWeight: number;
  readonly fromBalanceWeight: number;
  readonly owedWeight: number;
  readonly boardRate: number | null;
  readonly basisPurityPercent: number | null;
  readonly owedValue: number;
  readonly balanceAfter: number;
  readonly makingAmount: number;
  readonly stoneAmount: number;
  readonly hallmarkAmount: number;
  readonly pieces: readonly {
    readonly lineNo: number; readonly netWeight: number; readonly fineWeight: number; readonly allowanceWeight: number; readonly consumedWeight: number;
    readonly makingAmount: number; readonly owedValue: number;
  }[];
}

export interface KarigarBalance {
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly fineBalance: number;
  /** Dr (the karigar holds our metal) or Cr (the karigar is owed metal). */
  readonly side: string;
  readonly owedFine: number;
  readonly owedValue: number;
  readonly modifiedAt: string;
}

export interface KarigarLedgerRow {
  readonly id: string;
  readonly entryDate: string;
  readonly documentType: string;
  readonly documentId: string;
  readonly documentNumber: string;
  readonly debitWeight: number;
  readonly creditWeight: number;
  readonly runningBalance: number;
  readonly owedValueChange: number;
  readonly createdAt: string;
  readonly createdBy: string | null;
}

export interface KarigarLedger {
  readonly metalCode: string | null;
  readonly openingBalance: number;
  readonly closingBalance: number;
  readonly rows: readonly KarigarLedgerRow[];
}

export interface JobWorkCategoryOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: string;
  readonly metalId: string | null;
  readonly metalCode: string | null;
  readonly purityId: string | null;
  readonly purityPercent: number | null;
  readonly wastagePercent: number;
  readonly makingPerGram: number;
  readonly huidRequired: boolean;
  readonly mainCategoryName: string | null;
}

export interface JobWorkFormOptions {
  readonly branches: readonly BranchOption[];
  readonly categories: readonly JobWorkCategoryOption[];
  readonly purities: readonly PurityOption[];
  readonly today: string;
  readonly costVisible: boolean;
}

export interface KarigarLotOption {
  readonly id: string;
  readonly lotNo: string;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly purityId: string | null;
  readonly purityPercent: number;
  readonly openGrossWeight: number;
  readonly openFineWeight: number;
  readonly locationId: string | null;
}

export interface JobOrderLineOption {
  readonly id: string;
  readonly lineNo: number;
  readonly categoryCode: string;
  readonly description: string;
  readonly purityPercent: number;
  readonly piecesOrdered: number;
  readonly piecesReceived: number;
  readonly piecesOpen: number;
  readonly wastagePercent: number;
  readonly makingPerGram: number;
  readonly stoneDetails: string | null;
  readonly huidRequired: boolean;
}

/** A fine balance with its side: 12.912 g Dr / 2.922 g Cr. */
export const formatFine = (value: number) =>
  `${Math.abs(value).toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 })} g ${value < 0 ? 'Cr' : 'Dr'}`;

/** Fine-gold settlements (KarigarJobWork.md §2.1, Phase 4 C7b): owed metal paid with metal from stock, through Workflow approval. */
export type SettlementStatus = 'Draft' | 'Submitted' | 'Posted' | 'Rejected' | 'Cancelled';
export const SETTLEMENT_STATUSES: readonly SettlementStatus[] = ['Draft', 'Submitted', 'Posted', 'Rejected', 'Cancelled'];

export interface SettlementLine {
  readonly id: string;
  readonly lineNo: number;
  readonly lotId: string;
  readonly lotNumber: string;
  readonly categoryCode: string;
  readonly purityPercent: number;
  readonly grossWeight: number;
  readonly fineWeight: number;
  readonly stockValue: number | null;
}

/** Money (payable relieved, inventory cost, gain / loss) is null without inventory.cost.view. */
export interface MetalSettlement {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SettlementStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly metalId: string;
  readonly settlementDate: string;
  readonly totalFineWeight: number;
  readonly payableRelieved: number | null;
  readonly inventoryCost: number | null;
  readonly gainLoss: number | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
  readonly rejectionReason: string | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly note: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly SettlementLine[];
}

export interface MetalSettlementSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: SettlementStatus;
  readonly unitName: string | null;
  readonly partyName: string;
  readonly partyCode: string;
  readonly settlementDate: string;
  readonly totalFineWeight: number;
  readonly payableRelieved: number | null;
  readonly gainLoss: number | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
}

export interface MetalSettlementInput {
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly metalId: string | null;
  readonly settlementDate: string | null;
  readonly note: string | null;
  readonly lines: readonly { readonly lotId: string | null; readonly grossWeight: number | null }[];
}

/** Owed fine before and after; owed value and payable relieved need inventory.cost.view. The cost and gain / loss come after posting. */
export interface SettlementPreview {
  readonly metalCode: string | null;
  readonly settlementDate: string;
  readonly yearCode: string;
  readonly periodOpen: boolean;
  readonly owedFineBefore: number;
  readonly totalFineWeight: number;
  readonly owedFineAfter: number;
  readonly owedValueBefore: number | null;
  readonly payableRelieved: number | null;
  readonly owedValueAfter: number | null;
}
