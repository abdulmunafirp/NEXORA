/** Old-gold purchase and exchange (OldGoldExchange.md §1, Phase 4 C14a): API shapes of the Sales service. */
import type { AccountingStatus, AdvanceMode } from './salesModels';

export const OldGoldPermissions = {
  view: 'sales.oldgold.view',
  create: 'sales.oldgold.create',
  post: 'sales.oldgold.post',
  override: 'sales.oldgold.override',
  export: 'sales.oldgold.export',
  print: 'sales.oldgold.print',
  /** C14b: return customers' metal balances (cash, bank or gold). */
  returnBalance: 'sales.oldgold.return',
} as const;

export type OldGoldStatus = 'Draft' | 'Submitted' | 'Posted' | 'Cancelled';
export type OldGoldStockStatus = 'None' | 'Pending' | 'Received' | 'Failed';
/** PayOut: the shop pays the customer now. MetalCredit: the fine gold stays on the customer's metal balance for a later order or invoice. */
export type OldGoldSettlement = 'PayOut' | 'MetalCredit';

export const OLD_GOLD_STATUSES: readonly OldGoldStatus[] = ['Draft', 'Submitted', 'Posted', 'Cancelled'];
export const OLD_GOLD_STOCK_STATUSES: readonly OldGoldStockStatus[] = ['None', 'Pending', 'Received', 'Failed'];
export const OLD_GOLD_SETTLEMENTS: readonly OldGoldSettlement[] = ['PayOut', 'MetalCredit'];

export const OLD_GOLD_STATUS_LABELS: Readonly<Record<OldGoldStatus, string>> = { Draft: 'Draft', Submitted: 'Being posted', Posted: 'Posted', Cancelled: 'Cancelled' };
export const OLD_GOLD_STATUS_COLORS: Readonly<Record<OldGoldStatus, string>> = { Draft: 'default', Submitted: 'orange', Posted: 'green', Cancelled: 'default' };
export const OLD_GOLD_STOCK_LABELS: Readonly<Record<OldGoldStockStatus, string>> = {
  None: 'Not in stock', Pending: 'Receiving', Received: 'In stock', Failed: 'Not received (refused)',
};
export const OLD_GOLD_STOCK_COLORS: Readonly<Record<OldGoldStockStatus, string>> = { None: 'default', Pending: 'processing', Received: 'green', Failed: 'red' };
export const SETTLEMENT_LABELS: Readonly<Record<OldGoldSettlement, string>> = { PayOut: 'Paid out', MetalCredit: 'Metal credit' };
/** Ledger sources (CustomerMetalSources). */
export const METAL_SOURCE_LABELS: Readonly<Record<string, string>> = { OldGoldReceipt: 'Old-gold receipt', SalesInvoice: 'Sales invoice', OldGoldReturn: 'Balance returned' };

export interface OldGoldLine {
  readonly id: string;
  readonly lineNo: number;
  readonly categoryId: string;
  readonly categoryCode: string;
  readonly purityId: string;
  readonly purityCode: string;
  readonly description: string | null;
  readonly pieces: number;
  readonly grossWeight: number;
  readonly lessWeight: number;
  readonly netWeight: number;
  readonly testedPurityPercent: number;
  readonly fineWeight: number;
  readonly deductionPercent: number;
  readonly creditedFineWeight: number;
  readonly fineRate: number;
  readonly value: number;
  readonly lotId: string | null;
  readonly lotNumber: string | null;
}

/** A customer metal ledger row (credit +, debit −); `carriedValue` only with inventory.cost.view. */
export interface CustomerMetalLedgerRow {
  readonly id: string;
  readonly entryDate: string;
  readonly sourceType: string;
  readonly sourceId: string;
  readonly sourceNumber: string;
  readonly fineWeight: number;
  readonly carriedValue: number | null;
  readonly balanceFineAfter: number;
}

export interface OldGoldReceipt {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: OldGoldStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly receiptDate: string;
  readonly settlement: OldGoldSettlement;
  readonly orderId: string | null;
  readonly orderNumber: string | null;
  readonly locationId: string;
  readonly locationName: string;
  readonly paymentMode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly bankAccountName: string | null;
  readonly bankAccountKind: string | null;
  readonly paymentReference: string | null;
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly creditedFineWeight: number;
  readonly totalValue: number;
  readonly note: string | null;
  readonly rejectionReason: string | null;
  readonly submittedAt: string | null;
  readonly submittedBy: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly stockStatus: OldGoldStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly stockMessage: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly rowVersion: number;
  readonly lines: readonly OldGoldLine[];
  readonly ledger: readonly CustomerMetalLedgerRow[];
}

/** A list / export row: the walk-in mobile masked. */
export interface OldGoldReceiptSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: OldGoldStatus;
  readonly unitName: string | null;
  readonly customerName: string;
  readonly customerCode: string;
  readonly isWalkIn: boolean;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly receiptDate: string;
  readonly settlement: OldGoldSettlement;
  readonly orderNumber: string | null;
  readonly metalCode: string;
  readonly lineCount: number;
  readonly fineWeight: number;
  readonly creditedFineWeight: number;
  readonly totalValue: number;
  readonly paymentMode: AdvanceMode | null;
  readonly stockStatus: OldGoldStockStatus;
  readonly stockDocumentNumber: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
}

export interface OldGoldLineInput {
  readonly categoryId: string | null;
  readonly purityId: string | null;
  readonly description: string | null;
  readonly pieces: number | null;
  readonly grossWeight: number | null;
  readonly lessWeight: number | null;
  readonly testedPurityPercent: number | null;
  readonly deductionPercent: number | null;
}

/** As entered; the date is always today and every figure is the server's. */
export interface OldGoldReceiptInput {
  readonly unitId: string | null;
  readonly customerId: string | null;
  readonly walkInName: string | null;
  readonly walkInMobile: string | null;
  readonly settlement: OldGoldSettlement | null;
  readonly orderId: string | null;
  readonly locationId: string | null;
  readonly paymentMode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly paymentReference: string | null;
  readonly note: string | null;
  readonly lines: readonly OldGoldLineInput[];
}

export interface OldGoldPreviewLine {
  readonly lineNo: number;
  readonly netWeight: number;
  readonly testedPurityPercent: number;
  readonly fineWeight: number;
  readonly deductionPercent: number;
  readonly creditedFineWeight: number;
  readonly value: number;
}

/** The server's figures: the basis purity and its board rate, the fine rate, each line and the totals; whether Post asks for KYC. */
export interface OldGoldPreview {
  readonly metalCode: string;
  readonly basisPurityCode: string;
  readonly basisPurityPercent: number;
  readonly basisRate: number;
  readonly fineRate: number;
  readonly lines: readonly OldGoldPreviewLine[];
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly creditedFineWeight: number;
  readonly totalValue: number;
  readonly kycRequired: boolean;
}

export interface OldGoldOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

export interface OldGoldCategoryOption extends OldGoldOption {
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly mainCategoryName: string | null;
}

export interface OldGoldPurityOption {
  readonly id: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly code: string;
  readonly purityPercent: number;
}

/** Bank or cash account of the branch (number masked in the name). */
export interface OldGoldAccountOption {
  readonly id: string;
  readonly name: string;
  readonly kind: string;
}

/** What the drawer offers for a branch (and the customer's open Custom orders). */
export interface OldGoldFormOptions {
  readonly locations: readonly OldGoldOption[];
  readonly bankAccounts: readonly OldGoldAccountOption[];
  readonly categories: readonly OldGoldCategoryOption[];
  readonly purities: readonly OldGoldPurityOption[];
  readonly defaultDeductionPercent: number;
  readonly canOverrideDeduction: boolean;
  readonly orders: readonly OldGoldOption[];
  readonly hasWalkIn: boolean;
}

export interface OldGoldReceiptPrint {
  readonly receipt: OldGoldReceipt;
  readonly unitCode: string;
  readonly unitName: string;
  readonly companyName: string;
}

/** A customer's metal balance (branch + customer + metal); `carriedValue` only with inventory.cost.view. */
export interface CustomerMetalBalance {
  readonly id: string;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly metalId: string;
  readonly metalCode: string;
  readonly fineWeight: number;
  readonly carriedValue: number | null;
  readonly updatedAt: string;
}

export interface CustomerMetalLedgerPage {
  readonly balance: CustomerMetalBalance;
  readonly rows: readonly CustomerMetalLedgerRow[];
}

/** The customer: a walk-in by name with the mobile as the server gives it (masked on lists). */
export const oldGoldCustomer = (r: { readonly isWalkIn: boolean; readonly walkInName: string | null; readonly walkInMobile: string | null; readonly customerName: string; readonly customerCode: string }) =>
  (r.isWalkIn ? `${r.walkInName ?? r.customerName}${r.walkInMobile ? ` · ${r.walkInMobile}` : ''}` : `${r.customerName} (${r.customerCode})`);
