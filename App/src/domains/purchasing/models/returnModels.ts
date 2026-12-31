/** Purchase returns / debit notes (SupplierBills.md §2, Phase 4 C6b): API shapes of the Purchasing service. */
import type { BillStatus, LineKind } from './purchasingModels';

export const ReturnPermissions = {
  view: 'purchasing.return.view',
  create: 'purchasing.return.create',
  post: 'purchasing.return.post',
  export: 'purchasing.return.export',
} as const;

export type ReturnStockStatus = 'NotRequired' | 'Pending' | 'Issued' | 'Failed';

export const RETURN_STOCK_STATUSES: readonly ReturnStockStatus[] = ['NotRequired', 'Pending', 'Issued', 'Failed'];

export interface ReturnLine {
  readonly id: string;
  readonly lineNo: number;
  readonly billLineId: string;
  readonly billLineNo: number | null;
  readonly lineKind: LineKind;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly description: string | null;
  readonly lotId: string | null;
  readonly lotNumber: string | null;
  readonly pieceIds: readonly string[];
  readonly tagNumbers: readonly string[];
  readonly grossWeight: number | null;
  readonly netWeight: number | null;
  readonly fineWeight: number | null;
  readonly amount: number;
  readonly cgstAmount: number;
  readonly sgstAmount: number;
  readonly utgstAmount: number;
  readonly igstAmount: number;
  readonly cessAmount: number;
  readonly taxAmount: number;
  readonly stockValue: number | null;
}

export interface PurchaseReturn {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly billId: string;
  readonly billNumber: string;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly partyGstin: string | null;
  readonly returnDate: string;
  readonly reason: string;
  readonly taxTreatment: string;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly roundOff: number;
  readonly totalAmount: number;
  readonly stockValue: number | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
  readonly postedBy: string | null;
  readonly postedAt: string | null;
  readonly rejectionReason: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly rowVersion: number;
  readonly lines: readonly ReturnLine[];
}

export interface ReturnSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitName: string | null;
  readonly billId: string;
  readonly billNumber: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly returnDate: string;
  readonly lineCount: number;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly totalAmount: number;
  readonly stockStatus: ReturnStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
}

export interface ReturnLineInput {
  readonly billLineId: string;
  readonly grossWeight: number | null;
  readonly tagNumbers: readonly string[];
  readonly amount: number | null;
}

export interface ReturnInput {
  readonly billId: string;
  readonly returnDate: string | null;
  readonly reason: string | null;
  readonly roundOff: number | null;
  readonly lines: readonly ReturnLineInput[];
}

export interface ReturnPreviewLine {
  readonly lineNo: number;
  readonly billLineId: string;
  readonly billLineNo: number;
  readonly grossWeight: number | null;
  readonly fineWeight: number | null;
  readonly amount: number;
  readonly taxAmount: number;
  readonly remainingAmount: number;
}

export interface ReturnPreview {
  readonly yearCode: string;
  readonly periodOpen: boolean;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly roundOff: number;
  readonly totalAmount: number;
  readonly lines: readonly ReturnPreviewLine[];
}

export interface ReturnableLine {
  readonly billLineId: string;
  readonly lineNo: number;
  readonly lineKind: LineKind;
  readonly categoryCode: string;
  readonly description: string;
  readonly grossWeight: number | null;
  readonly amount: number;
  readonly returnedGrossWeight: number | null;
  readonly returnedAmount: number;
  readonly remainingGrossWeight: number | null;
  readonly remainingAmount: number;
  readonly lotNumber: string | null;
  readonly lotOpenWeight: number | null;
}

export interface BillReturn {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly returnDate: string;
  readonly totalAmount: number;
  readonly stockStatus: ReturnStockStatus;
  readonly accountingStatus: string;
}

/** What a bill can still return (GET /bills/{id}/returnable). */
export interface ReturnableBill {
  readonly billId: string;
  readonly billNumber: string | null;
  readonly status: BillStatus;
  readonly partyName: string;
  readonly partyCode: string;
  readonly billDate: string;
  readonly totalAmount: number;
  readonly stockAvailable: boolean;
  readonly maxRoundOff: number;
  readonly today: string;
  readonly lines: readonly ReturnableLine[];
  readonly returns: readonly BillReturn[];
}

export const STOCK_STATUS_LABELS: Readonly<Record<ReturnStockStatus, string>> = {
  NotRequired: 'Value only', Pending: 'Pending', Issued: 'Issued', Failed: 'Failed',
};
