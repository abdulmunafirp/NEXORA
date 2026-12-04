import type { Journal, JournalLineRequest, JournalStatus } from './journalModels';

/** Receipt, payment and contra vouchers (VoucherManagement.md) – typed journals of the Accounting Engine. */
export type VoucherType = 'Receipt' | 'Payment' | 'Contra';

export const VOUCHER_TYPES: readonly VoucherType[] = ['Receipt', 'Payment', 'Contra'];

export const VOUCHER_TYPE_LABEL: Readonly<Record<VoucherType, string>> = { Receipt: 'Receipt', Payment: 'Payment', Contra: 'Contra' };

export interface VoucherListItem {
  readonly id: string;
  readonly voucherType: VoucherType;
  readonly draftNumber: string;
  readonly number: string | null;
  readonly status: JournalStatus;
  readonly journalDate: string;
  readonly organizationUnitId: string;
  readonly unitCode: string | null;
  readonly bankAccountId: string;
  readonly bankAccountName: string | null;
  readonly counterBankAccountId: string | null;
  readonly counterBankAccountName: string | null;
  readonly partyId: string | null;
  readonly partyName: string | null;
  readonly payee: string | null;
  readonly instrumentNo: string | null;
  readonly narration: string;
  readonly amount: number;
  readonly currencyCode: string;
  readonly createdByName: string | null;
  readonly createdAt: string;
  readonly rowVersion: number;
  /** Phase 3 C9: active attachments (Document service events). */
  readonly attachmentCount?: number;
}

export interface Voucher {
  readonly journal: Journal;
  readonly voucherType: VoucherType;
  readonly voucherMode: string | null;
  readonly bankAccountId: string;
  readonly bankAccountName: string | null;
  readonly counterBankAccountId: string | null;
  readonly counterBankAccountName: string | null;
  readonly partyId: string | null;
  readonly partyCode: string | null;
  readonly partyName: string | null;
  readonly payee: string | null;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly amount: number;
  /** Open items this draft proposes to settle (applied at posting). */
  readonly allocations: readonly VoucherAllocation[];
}

/** An open item a receipt / payment voucher settles, and the amount. */
export interface VoucherAllocation {
  readonly openItemId: string;
  readonly amount: number;
}

/** Body of create / edit. Receipt lines are credits, payment lines debits; contra uses `amount` and no lines. */
export interface VoucherRequest {
  readonly voucherType: VoucherType;
  readonly journalDate: string;
  readonly organizationUnitId: string | null;
  readonly bankAccountId: string;
  readonly counterBankAccountId: string | null;
  readonly partyId: string | null;
  readonly payee: string | null;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly narration: string;
  readonly amount: number | null;
  readonly lines: readonly JournalLineRequest[];
  readonly allocations: readonly VoucherAllocation[];
}

export interface VoucherPrintLine {
  readonly lineNo: number;
  readonly accountCode: string | null;
  readonly accountName: string | null;
  readonly partyName: string | null;
  readonly documentRef: string | null;
  readonly description: string | null;
  readonly debit: number;
  readonly credit: number;
  readonly isGenerated: boolean;
}

export interface VoucherPrint {
  readonly companyCode: string;
  readonly companyName: string;
  readonly voucherType: VoucherType;
  readonly number: string | null;
  readonly draftNumber: string;
  readonly status: JournalStatus;
  readonly journalDate: string;
  readonly branchCode: string | null;
  readonly bankAccountName: string | null;
  readonly bankName: string | null;
  readonly accountNumberMasked: string | null;
  readonly counterBankAccountName: string | null;
  readonly partyName: string | null;
  readonly payee: string | null;
  readonly instrumentNo: string | null;
  readonly instrumentDate: string | null;
  readonly narration: string;
  readonly lines: readonly VoucherPrintLine[];
  readonly amount: number;
  readonly currencyCode: string;
  readonly preparedBy: string | null;
  readonly submittedBy: string | null;
  readonly postedBy: string | null;
  readonly approvedAt: string | null;
  readonly postedAt: string | null;
}

export const VoucherLimits = { payee: 200, instrument: 50 } as const;
