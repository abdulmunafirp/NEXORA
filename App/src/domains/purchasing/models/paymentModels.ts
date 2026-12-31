/** Supplier payments (SupplierPayments.md, Phase 4 C6a): API shapes of the Purchasing service. */
import type { BillStatus, BranchOption } from './purchasingModels';

export const PaymentPermissions = {
  view: 'purchasing.payment.view',
  create: 'purchasing.payment.create',
  post: 'purchasing.payment.post',
  discount: 'purchasing.payment.discount',
  export: 'purchasing.payment.export',
} as const;

export type PaymentMode = 'BankTransfer' | 'Cheque' | 'Cash' | 'Upi';

export const PAYMENT_MODES: readonly PaymentMode[] = ['BankTransfer', 'Cheque', 'Cash', 'Upi'];

export const MODE_LABELS: Readonly<Record<PaymentMode, string>> = { BankTransfer: 'Bank transfer', Cheque: 'Cheque', Cash: 'Cash', Upi: 'UPI' };

export interface PaymentAllocation {
  readonly id: string;
  readonly lineNo: number;
  readonly openItemId: string;
  readonly documentRef: string;
  readonly billId: string | null;
  readonly supplierBillNo: string | null;
  readonly documentDate: string;
  readonly dueDate: string;
  readonly outstandingAmount: number;
  readonly discountAmount: number;
  readonly discountOverridden: boolean;
  readonly amount: number;
}

export interface SupplierPayment {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly partyId: string;
  readonly partyName: string;
  readonly partyCode: string;
  readonly paymentDate: string;
  readonly mode: PaymentMode;
  readonly bankAccountId: string;
  readonly bankAccountName: string;
  readonly bankAccountKind: string;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly paidAmount: number;
  readonly discountAmount: number;
  readonly allocatedAmount: number;
  readonly advanceAmount: number;
  readonly note: string | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
  readonly postedBy: string | null;
  readonly postedAt: string | null;
  readonly rejectionReason: string | null;
  readonly accountingStatus: string;
  readonly journalId: string | null;
  readonly journalNumber: string | null;
  readonly accountingMessage: string | null;
  readonly rowVersion: number;
  readonly allocations: readonly PaymentAllocation[];
}

export interface PaymentSummary {
  readonly id: string;
  readonly number: string | null;
  readonly draftRef: string;
  readonly status: BillStatus;
  readonly unitName: string | null;
  readonly partyName: string;
  readonly partyCode: string;
  readonly paymentDate: string;
  readonly mode: PaymentMode;
  readonly bankAccountName: string;
  readonly instrumentNo: string | null;
  readonly allocationCount: number;
  readonly paidAmount: number;
  readonly discountAmount: number;
  readonly advanceAmount: number;
  readonly accountingStatus: string;
  readonly journalNumber: string | null;
}

export interface PaymentAllocationInput {
  readonly documentRef: string;
  readonly amount: number | null;
  readonly discount: number | null;
}

export interface PaymentInput {
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly paymentDate: string | null;
  readonly mode: PaymentMode | null;
  readonly bankAccountId: string | null;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly paidAmount: number | null;
  readonly note: string | null;
  readonly allocations: readonly PaymentAllocationInput[];
}

export interface PaymentPreviewLine {
  readonly lineNo: number;
  readonly documentRef: string;
  readonly outstandingAmount: number;
  readonly proposedDiscount: number;
  readonly discountAmount: number;
  readonly discountOverridden: boolean;
  readonly amount: number;
}

export interface PaymentPreview {
  readonly yearCode: string;
  readonly periodOpen: boolean;
  readonly outstandingTotal: number;
  readonly paidAmount: number;
  readonly discountAmount: number;
  readonly allocatedAmount: number;
  readonly advanceAmount: number;
  readonly lines: readonly PaymentPreviewLine[];
}

export interface OpenItemOption {
  readonly id: string;
  readonly documentRef: string;
  readonly billId: string | null;
  readonly supplierBillNo: string | null;
  readonly kind: string;
  readonly side: 'Dr' | 'Cr';
  readonly journalNumber: string;
  readonly documentDate: string;
  readonly dueDate: string;
  readonly originalAmount: number;
  readonly openAmount: number;
  readonly proposedDiscount: number;
}

export interface PartyOpenItems {
  readonly partyId: string;
  readonly balance: number;
  readonly openCredit: number;
  readonly openDebit: number;
  readonly earlyDiscountPercent: number | null;
  readonly earlyDiscountDays: number;
  readonly defaultPaymentMode: string | null;
  readonly payables: readonly OpenItemOption[];
  readonly availableCredit: readonly OpenItemOption[];
}

export interface BankAccountOption {
  readonly id: string;
  readonly name: string;
  readonly kind: 'Bank' | 'Cash';
  readonly maskedNumber: string | null;
}

export interface PaymentFormOptions {
  readonly branches: readonly BranchOption[];
  readonly modes: readonly PaymentMode[];
  readonly today: string;
  readonly cashLimit: number;
  readonly maxChequeDays: number;
  readonly canChangeDiscount: boolean;
}
