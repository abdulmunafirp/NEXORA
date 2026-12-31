/** Supplier bills (SupplierBills.md, Phase 4 C5): API shapes of the Purchasing service. */

export const PurchasingPermissions = {
  view: 'purchasing.bill.view',
  create: 'purchasing.bill.create',
  post: 'purchasing.bill.post',
  export: 'purchasing.bill.export',
  overrideTax: 'purchasing.bill.override-tax',
} as const;

/** Owner type of a bill's attachments in the Document service. */
export const BILL_ATTACHMENT_OWNER = 'purchasing.bill';

export type BillStatus = 'Draft' | 'Submitted' | 'Posted' | 'Rejected' | 'Cancelled';
export type LineKind = 'Metal' | 'Jewellery' | 'Stone' | 'Service';

export const BILL_STATUSES: readonly BillStatus[] = ['Draft', 'Submitted', 'Posted', 'Rejected', 'Cancelled'];

export const STATUS_COLORS: Readonly<Record<string, string>> = {
  Draft: 'default', Submitted: 'gold', Posted: 'green', Rejected: 'red', Cancelled: 'default', Pending: 'gold', Failed: 'red', Received: 'green', NotRequired: 'default',
  Issued: 'green',
};

export interface BillLine {
  readonly id: string;
  readonly lineNo: number;
  readonly lineKind: LineKind;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly metalId: string | null;
  readonly purityId: string | null;
  readonly purityPercent: number | null;
  readonly description: string;
  readonly grossWeight: number | null;
  readonly stoneWeight: number | null;
  readonly netWeight: number | null;
  readonly fineWeight: number | null;
  readonly amount: number;
  readonly hsnCode: string | null;
  readonly taxCodeId: string | null;
  readonly taxCode: string | null;
  readonly defaultTaxCodeId: string | null;
  readonly taxRatePercent: number | null;
  readonly cgstAmount: number;
  readonly sgstAmount: number;
  readonly utgstAmount: number;
  readonly igstAmount: number;
  readonly cessAmount: number;
  readonly taxAmount: number;
  readonly lotId: string | null;
  readonly lotNumber: string | null;
}

export interface SupplierBill {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly partyGstin: string | null;
  readonly partyStateCode: string | null;
  readonly partyRegistrationType: string | null;
  readonly supplierBillNo: string;
  readonly billDate: string;
  readonly dueDate: string;
  readonly locationId: string | null;
  readonly locationName: string | null;
  readonly interState: boolean;
  readonly taxTreatment: string;
  readonly gstLabel: string;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly roundOff: number;
  readonly totalAmount: number;
  readonly taxOverridden: boolean;
  readonly attachmentCount: number;
  readonly note: string | null;
  readonly approvalType: string | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
  readonly postedBy: string | null;
  readonly postedAt: string | null;
  readonly rejectionReason: string | null;
  readonly accountingStatus: string;
  readonly journalId: string | null;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly stockStatus: string;
  readonly stockDocumentId: string | null;
  readonly stockDocumentNumber: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
  readonly lines: readonly BillLine[];
}

export interface BillSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitName: string | null;
  readonly partyName: string;
  readonly partyCode: string;
  readonly supplierBillNo: string;
  readonly billDate: string;
  readonly dueDate: string;
  readonly lineCount: number;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly totalAmount: number;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
  readonly stockStatus: string;
  readonly stockDocumentNumber: string | null;
  readonly attachmentCount: number;
  readonly taxOverridden: boolean;
}

/** A line as entered; useBoardRate asks the server for amount = fine × basis board rate. */
export interface BillLineInput {
  readonly categoryId: string | null;
  readonly description: string | null;
  readonly purityId: string | null;
  readonly purityPercent: number | null;
  readonly grossWeight: number | null;
  readonly stoneWeight: number | null;
  readonly amount: number | null;
  readonly useBoardRate: boolean;
  readonly taxCodeId: string | null;
}

export interface BillInput {
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly supplierBillNo: string | null;
  readonly billDate: string | null;
  readonly dueDate: string | null;
  readonly locationId: string | null;
  readonly roundOff: number | null;
  readonly taxCodeId: string | null;
  readonly note: string | null;
  readonly lines: readonly BillLineInput[];
}

export interface BoardRateHint {
  readonly metalId: string;
  readonly metalCode: string;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly ratePerGram: number | null;
  readonly rateDate: string | null;
}

export interface BillPreviewLine {
  readonly lineNo: number;
  readonly lineKind: LineKind;
  readonly categoryCode: string;
  readonly purityPercent: number | null;
  readonly grossWeight: number | null;
  readonly stoneWeight: number | null;
  readonly netWeight: number | null;
  readonly fineWeight: number | null;
  readonly amount: number;
  readonly taxCode: string | null;
  readonly taxRatePercent: number | null;
  readonly taxAmount: number;
}

export interface BillPreview {
  readonly billDate: string;
  readonly dueDate: string;
  readonly yearCode: string;
  readonly interState: boolean;
  readonly taxTreatment: string;
  readonly gstLabel: string;
  readonly taxPending: boolean;
  readonly taxOverridden: boolean;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly roundOff: number;
  readonly totalAmount: number;
  readonly lines: readonly BillPreviewLine[];
  readonly boardRates: readonly BoardRateHint[];
}

export interface SupplierOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly supplierType: string | null;
  readonly isKarigar: boolean;
  readonly registrationType: string | null;
  readonly stateCode: string | null;
  readonly creditDays: number;
  readonly chargesGst: boolean;
  /** Payment modal only: the karigar's metal balances of the branch (with purchasing.metal.view). */
  readonly metalBalances?: readonly { readonly metalId: string; readonly metalCode: string | null; readonly fineBalance: number; readonly owedFine: number }[];
}

export interface CategoryOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: LineKind;
  readonly metalId: string | null;
  readonly metalCode: string | null;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly purityPercent: number | null;
  readonly hsnCode: string | null;
  readonly mainCategoryName: string | null;
}

export interface PurityOption {
  readonly id: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly code: string;
  readonly name: string;
  readonly purityPercent: number;
  readonly isRateBasis: boolean;
}

export interface LocationOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly locationType: string;
  readonly warehouseName: string;
}

export interface TaxCodeOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly treatment: string;
  readonly ratePercent: number | null;
}

export interface BranchOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

export interface BillFormOptions {
  readonly branches: readonly BranchOption[];
  readonly categories: readonly CategoryOption[];
  readonly purities: readonly PurityOption[];
  readonly taxCodes: readonly TaxCodeOption[];
  readonly today: string;
  readonly maxRoundOff: number;
  readonly attachmentRequired: boolean;
  readonly canOverrideTax: boolean;
}

/** Stock lines (received into Inventory) carry weights; Stone and Service lines only an amount. */
export const isStockKind = (kind: LineKind | undefined | null) => kind === 'Metal' || kind === 'Jewellery';

/** Weight in grams with three decimals (12.345 g). */
export const formatWeight = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `${value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 })} g`);

/** Money with two decimals and Indian grouping (₹1,23,456.00). */
export const formatMoney = (value: number | null | undefined) =>
  (value === null || value === undefined ? '—' : `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);
