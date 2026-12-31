/** Customer receipts, refunds and the credit position (SalesReturnsAndReceipts.md §2 – §4, Phase 4 C10a): API shapes of the Sales service. */
import type { AccountingStatus, AdvanceMode } from './salesModels';

export const ReceiptPermissions = {
  view: 'sales.receipt.view',
  create: 'sales.receipt.create',
  post: 'sales.receipt.post',
  export: 'sales.receipt.export',
  print: 'sales.receipt.print',
  discount: 'sales.receipt.discount',
  refund: 'sales.receipt.refund',
} as const;

export type CustomerMoneyStatus = 'Draft' | 'Submitted' | 'Posted' | 'Rejected' | 'Cancelled';
export const MONEY_STATUSES: readonly CustomerMoneyStatus[] = ['Draft', 'Submitted', 'Posted', 'Rejected', 'Cancelled'];
export const MONEY_STATUS_LABELS: Readonly<Record<CustomerMoneyStatus, string>> = {
  Draft: 'Draft', Submitted: 'Being posted', Posted: 'Posted', Rejected: 'Rejected', Cancelled: 'Cancelled',
};
export const MONEY_STATUS_COLORS: Readonly<Record<CustomerMoneyStatus, string>> = {
  Draft: 'default', Submitted: 'processing', Posted: 'green', Rejected: 'red', Cancelled: 'default',
};

/** An open item of the customer in the Accounting Engine (receipt grid: Invoice / Opening debits; refund grid: Advance / CreditNote credits). */
export interface CustomerOpenItem {
  readonly id: string;
  readonly unitId: string | null;
  readonly kind: string;
  readonly documentRef: string;
  readonly documentDate: string | null;
  readonly dueDate: string | null;
  readonly originalAmount: number;
  readonly openAmount: number;
  readonly overdueDays: number | null;
  readonly orderId: string | null;
  readonly orderNumber: string | null;
}

/** Fields shared by receipts and refunds (the account carries the masked number only). */
interface CustomerMoneyBase {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: CustomerMoneyStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly customerId: string;
  readonly customerName: string;
  readonly customerCode: string;
  readonly mode: AdvanceMode;
  readonly bankAccountId: string;
  readonly bankAccountName: string;
  readonly bankAccountKind: string;
  readonly reference: string | null;
  readonly chequeNumber: string | null;
  readonly chequeDate: string | null;
  readonly amount: number;
  readonly rejectionReason: string | null;
  readonly submittedAt: string | null;
  readonly submittedBy: string | null;
  readonly postedAt: string | null;
  readonly postedBy: string | null;
  readonly cancelledAt: string | null;
  readonly cancelledBy: string | null;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly createdAt: string;
  readonly createdBy: string | null;
  readonly rowVersion: number;
}

export interface CustomerReceiptAllocation {
  readonly id: string;
  readonly lineNo: number;
  readonly openItemId: string;
  readonly documentRef: string;
  readonly documentDate: string | null;
  readonly dueDate: string | null;
  readonly openAmount: number;
  readonly amount: number;
  readonly discount: number;
}

export interface CustomerReceipt extends CustomerMoneyBase {
  readonly receiptDate: string;
  readonly allocated: number;
  readonly discount: number;
  readonly onAccount: number;
  readonly notes: string | null;
  readonly allocations: readonly CustomerReceiptAllocation[];
}

export interface CustomerRefundAllocation {
  readonly id: string;
  readonly lineNo: number;
  readonly openItemId: string;
  readonly documentRef: string;
  readonly kind: string;
  readonly documentDate: string | null;
  readonly openAmount: number;
  readonly amount: number;
  readonly advanceId: string | null;
}

export interface CustomerRefund extends CustomerMoneyBase {
  readonly refundDate: string;
  readonly reason: string;
  readonly allocations: readonly CustomerRefundAllocation[];
}

/** A row of the receipt / refund lists (allocated, discount and on account are zero for refunds). */
export interface CustomerMoneySummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: CustomerMoneyStatus;
  readonly unitName: string | null;
  readonly customerName: string;
  readonly customerCode: string;
  readonly date: string;
  readonly mode: AdvanceMode;
  readonly bankAccountName: string;
  readonly reference: string | null;
  readonly amount: number;
  readonly allocated: number;
  readonly discount: number;
  readonly onAccount: number;
  readonly allocationCount: number;
  readonly accountingStatus: AccountingStatus;
  readonly journalNumber: string | null;
  readonly createdAt: string;
}

interface CustomerMoneyInputBase {
  readonly unitId: string | null;
  readonly customerId: string | null;
  readonly mode: AdvanceMode | null;
  readonly bankAccountId: string | null;
  readonly amount: number | null;
  readonly reference: string | null;
  readonly chequeNumber: string | null;
  readonly chequeDate: string | null;
}

export interface CustomerReceiptInput extends CustomerMoneyInputBase {
  readonly notes: string | null;
  readonly allocations: readonly { readonly openItemId: string; readonly amount: number; readonly discount: number | null }[];
}

export interface CustomerRefundInput extends CustomerMoneyInputBase {
  readonly reason: string | null;
  readonly allocations: readonly { readonly openItemId: string; readonly amount: number }[];
}

export interface CustomerReceiptPrint {
  readonly receipt: CustomerReceipt;
  readonly unitCode: string;
  readonly unitName: string;
  readonly companyName: string;
}

export interface CustomerRefundPrint {
  readonly refund: CustomerRefund;
  readonly unitCode: string;
  readonly unitName: string;
  readonly companyName: string;
}

export type CreditLimitAction = 'Warn' | 'Block' | 'Approve';

/** The customer's credit position (§4.1): limit (null = unlimited), balance, pending credit, exposure and the company's action. */
export interface CustomerCreditStatus {
  readonly customerId: string;
  readonly creditLimit: number | null;
  readonly balance: number;
  readonly pendingCredit: number;
  readonly exposure: number;
  readonly available: number | null;
  readonly action: CreditLimitAction;
  readonly creditDays: number;
}

export const OPEN_ITEM_KIND_LABELS: Readonly<Record<string, string>> = {
  Invoice: 'Invoice', Opening: 'Opening balance', Advance: 'Advance', CreditNote: 'Credit note',
};
