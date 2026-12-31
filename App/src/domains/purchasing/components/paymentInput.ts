import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { roundAmount, suggestOldestFirst } from '@/domains/accounts/models/allocationRules';
import { AppError } from '@/shared/errors/AppError';
import type { OpenItemOption, PaymentFormOptions, PaymentInput, PaymentMode, SupplierPayment } from '../models/paymentModels';

/** What the user entered on one open item of the grid; discount null = the server's proposal. */
export interface LineForm {
  readonly amount?: number | null;
  readonly discount?: number | null;
}

export interface PaymentForm {
  readonly unitId?: string | null;
  readonly partyId?: string | null;
  readonly paymentDate?: Dayjs | null;
  readonly mode?: PaymentMode | null;
  readonly bankAccountId?: string | null;
  readonly instrumentNo?: string | null;
  readonly instrumentDate?: Dayjs | null;
  readonly paidAmount?: number | null;
  readonly note?: string | null;
  /** Grid values by document ref (our bill number). */
  readonly lines?: Readonly<Record<string, LineForm | undefined>>;
}

const text = (value: string | null | undefined) => value?.trim() || null;
const date = (value: Dayjs | null | undefined) => (value ? value.format('YYYY-MM-DD') : null);
const positive = (value: number | null | undefined) => (value ?? 0) > 0;

/** The API input: only grid lines with an amount or a discount are allocations; the server computes every figure. */
export function toPaymentInput(form: PaymentForm): PaymentInput {
  const lines = Object.entries(form.lines ?? {}).filter(([, l]) => positive(l?.amount) || positive(l?.discount));
  return {
    unitId: form.unitId ?? null, partyId: form.partyId ?? null, paymentDate: date(form.paymentDate), mode: form.mode ?? null,
    bankAccountId: form.bankAccountId ?? null, instrumentNo: text(form.instrumentNo), instrumentDate: date(form.instrumentDate),
    paidAmount: form.paidAmount ?? null, note: text(form.note),
    allocations: lines.map(([documentRef, l]) => ({ documentRef, amount: l?.amount ?? 0, discount: l?.discount ?? null })),
  };
}

/** The form values of a saved draft (a discount is kept only when it was changed from the proposal). */
export function fromPayment(payment: SupplierPayment): PaymentForm {
  const lines: Record<string, LineForm> = {};
  payment.allocations.forEach((a) => { lines[a.documentRef] = { amount: a.amount, discount: a.discountOverridden ? a.discountAmount : null }; });
  return {
    unitId: payment.unitId, partyId: payment.partyId, paymentDate: dayjs(payment.paymentDate), mode: payment.mode, bankAccountId: payment.bankAccountId,
    instrumentNo: payment.instrumentNo, instrumentDate: payment.instrumentDate ? dayjs(payment.instrumentDate) : null, paidAmount: payment.paidAmount,
    note: payment.note, lines,
  };
}

/** A new payment: the first branch, today (company date), bank transfer. */
export const newPayment = (options: PaymentFormOptions): PaymentForm => ({
  unitId: options.branches[0]?.id ?? null, paymentDate: dayjs(options.today), mode: 'BankTransfer', lines: {},
});

/**
 * Allocate all (SupplierPayments.md §1.2): oldest due first until *Paying* is used up; a line settled in full keeps the proposed
 * discount. Without *Paying* every line is settled and *Paying* follows from the server preview.
 */
export function allocateAll(items: readonly OpenItemOption[], paying: number | null | undefined): Record<string, LineForm> {
  const needed = items.map((i) => ({ ...i, openAmount: roundAmount(i.openAmount - i.proposedDiscount) }));
  const amounts = paying ? suggestOldestFirst(needed, paying) : new Map(needed.map((i) => [i.id, i.openAmount]));
  const lines: Record<string, LineForm> = {};
  needed.forEach((i) => {
    const amount = amounts.get(i.id) ?? 0;
    lines[i.documentRef] = { amount, discount: amount === i.openAmount ? null : 0 };
  });
  return lines;
}

/** Server field (`Payment.BankAccountId`, `allocations[2].amount`) → form path; allocation errors stay in the message. */
function toFieldPath(field: string): string | null {
  const name = field.replace(/^payment\./i, '');
  if (/^allocations/i.test(name)) return null;
  return name.charAt(0).toLowerCase() + name.slice(1);
}

/** Shows server validation errors next to the header fields. Returns false so the message is also shown. */
export function applyPaymentFieldErrors(form: FormInstance<PaymentForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const fields = error.errors.map((e) => ({ name: e.field ? toFieldPath(e.field) : null, errors: [e.message] })).filter((f) => f.name);
  form.setFields(fields.map((f) => ({ name: f.name as never, errors: f.errors })));
  return false;
}
