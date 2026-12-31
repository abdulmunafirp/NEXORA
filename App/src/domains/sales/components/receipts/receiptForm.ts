import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { AppError } from '@/shared/errors/AppError';
import type { AdvanceMode, SalesFormOptions } from '../../models/salesModels';
import type { CustomerOpenItem, CustomerReceipt, CustomerReceiptInput, CustomerRefund, CustomerRefundInput } from '../../models/receiptModels';

/** What the user entered on one open item of a grid (by the Engine's open item id). */
export interface AllocationForm {
  readonly amount?: number | null;
  readonly discount?: number | null;
}

/** The header shared by the New receipt and New refund drawers; the date is always today (the server's date). */
export interface MoneyForm {
  readonly unitId?: string | null;
  readonly customerId?: string | null;
  readonly mode?: AdvanceMode | null;
  readonly bankAccountId?: string | null;
  readonly amount?: number | null;
  readonly reference?: string | null;
  readonly chequeNumber?: string | null;
  readonly chequeDate?: Dayjs | null;
  /** Receipt notes or refund reason. */
  readonly note?: string | null;
  readonly allocations?: Readonly<Record<string, AllocationForm | undefined>>;
}

export const MONEY_HEADER_FIELDS = ['unitId', 'customerId', 'mode', 'bankAccountId', 'amount', 'reference', 'chequeNumber', 'chequeDate', 'notes', 'reason'] as const;

const text = (value: string | null | undefined) => value?.trim() || null;
const positive = (value: number | null | undefined) => (value ?? 0) > 0;
const round2 = (value: number) => Math.round(value * 100) / 100;

function header(f: MoneyForm) {
  const cheque = f.mode === 'Cheque';
  return {
    unitId: f.unitId ?? null, customerId: f.customerId ?? null, mode: f.mode ?? null, bankAccountId: f.bankAccountId ?? null, amount: f.amount ?? null,
    reference: text(f.reference), chequeNumber: cheque ? text(f.chequeNumber) : null, chequeDate: cheque && f.chequeDate ? f.chequeDate.format('YYYY-MM-DD') : null,
  };
}

const entries = (f: MoneyForm) => Object.entries(f.allocations ?? {}).filter(([, a]) => positive(a?.amount) || positive(a?.discount));

export const toReceiptInput = (f: MoneyForm): CustomerReceiptInput => ({
  ...header(f), notes: text(f.note),
  allocations: entries(f).map(([openItemId, a]) => ({ openItemId, amount: a?.amount ?? 0, discount: positive(a?.discount) ? a?.discount ?? null : null })),
});

export const toRefundInput = (f: MoneyForm): CustomerRefundInput => ({
  ...header(f), reason: text(f.note), allocations: entries(f).map(([openItemId, a]) => ({ openItemId, amount: a?.amount ?? 0 })),
});

function fromHeader(d: CustomerReceipt | CustomerRefund): MoneyForm {
  return {
    unitId: d.unitId, customerId: d.customerId, mode: d.mode, bankAccountId: d.bankAccountId, amount: d.amount, reference: d.reference,
    chequeNumber: d.chequeNumber, chequeDate: d.chequeDate ? dayjs(d.chequeDate) : null,
  };
}

export function fromReceipt(r: CustomerReceipt): MoneyForm {
  const allocations: Record<string, AllocationForm> = {};
  r.allocations.forEach((a) => { allocations[a.openItemId] = { amount: a.amount, discount: a.discount || null }; });
  return { ...fromHeader(r), note: r.notes, allocations };
}

export function fromRefund(r: CustomerRefund): MoneyForm {
  const allocations: Record<string, AllocationForm> = {};
  r.allocations.forEach((a) => { allocations[a.openItemId] = { amount: a.amount }; });
  return { ...fromHeader(r), note: r.reason, allocations };
}

/** A new receipt or refund: the only branch when there is one, bank transfer. */
export const newMoney = (options: SalesFormOptions): MoneyForm => ({
  unitId: options.branches.length === 1 ? options.branches[0]?.id ?? null : null, mode: 'BankTransfer', allocations: {},
});

/** Oldest due first until `amount` is used up (every item in full without an amount); discounts already entered stay. */
export function allocateOldestFirst(items: readonly CustomerOpenItem[], amount: number | null | undefined, current: MoneyForm['allocations']) {
  const ordered = [...items].sort((a, b) => (a.dueDate ?? a.documentDate ?? '').localeCompare(b.dueDate ?? b.documentDate ?? '') || a.documentRef.localeCompare(b.documentRef));
  let remaining = amount ?? Number.POSITIVE_INFINITY;
  const result: Record<string, AllocationForm> = {};
  for (const item of ordered) {
    const discount = current?.[item.id]?.discount ?? 0;
    const take = round2(Math.max(0, Math.min(remaining, item.openAmount - discount)));
    result[item.id] = { amount: take || null, discount: discount || null };
    remaining = round2(remaining - take);
  }
  return result;
}

/** Allocated money, discount and the rest (on account for a receipt) from the form values. */
export function moneyTotals(f: MoneyForm) {
  const list = Object.values(f.allocations ?? {});
  const allocated = round2(list.reduce((s, a) => s + (a?.amount ?? 0), 0));
  const discount = round2(list.reduce((s, a) => s + (a?.discount ?? 0), 0));
  return { allocated, discount, rest: round2((f.amount ?? 0) - allocated) };
}

/** Server field errors next to the header fields (`receipt.chequeNumber` → chequeNumber; notes / reason → note). Returns false so the message shows too. */
export function applyMoneyErrors(form: FormInstance<MoneyForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const known = new Set<string>(MONEY_HEADER_FIELDS);
  const fields = error.errors
    .map((e) => ({ raw: (e.field ?? '').replace(/^(receipt|refund)\./i, ''), message: e.message }))
    .map((e) => ({ name: e.raw.charAt(0).toLowerCase() + e.raw.slice(1), message: e.message }))
    .filter((e) => known.has(e.name))
    .map((e) => ({ name: (e.name === 'notes' || e.name === 'reason' ? 'note' : e.name) as never, errors: [e.message] }));
  form.setFields(fields);
  return false;
}
