import type { FormInstance } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import type { ReturnTenderMode, SalesReturn, SalesReturnInput } from '../../models/returnModels';

/** One refund (or the credit left) of the credit note. */
export interface ReturnTenderForm {
  readonly mode?: ReturnTenderMode | null;
  readonly amount?: number | null;
  readonly bankAccountId?: string | null;
  readonly reference?: string | null;
}

/** The New sales return screen: the invoice, the lines taken back, the reason and how the credit note is settled. */
export interface ReturnForm {
  readonly invoiceId?: string | null;
  readonly lineIds?: readonly string[];
  readonly reason?: string | null;
  readonly tenders?: readonly ReturnTenderForm[];
}

const FIELDS: Readonly<Record<string, string>> = { invoiceId: 'invoiceId', invoiceLineIds: 'lineIds', reason: 'reason', tenders: 'tenders' };

const text = (value: string | null | undefined) => value?.trim() || null;
export const round2 = (value: number) => Math.round(value * 100) / 100;

export const toReturnInput = (f: ReturnForm): SalesReturnInput => ({
  invoiceId: f.invoiceId ?? null,
  reason: text(f.reason),
  invoiceLineIds: [...(f.lineIds ?? [])],
  tenders: (f.tenders ?? []).map((t) => ({
    mode: t.mode ?? null, amount: t.amount ?? null, bankAccountId: t.mode && t.mode !== 'Credit' ? t.bankAccountId ?? null : null, reference: text(t.reference),
  })),
});

export const fromReturn = (r: SalesReturn): ReturnForm => ({
  invoiceId: r.invoiceId,
  lineIds: r.lines.map((l) => l.invoiceLineId),
  reason: r.reason,
  tenders: r.tenders.map((t) => ({ mode: t.mode, amount: t.amount, bankAccountId: t.bankAccountId, reference: t.reference })),
});

/** A new return of the invoice: no line chosen yet, one tender to be filled once the total is known. */
export const newReturn = (invoiceId: string | null): ReturnForm => ({ invoiceId, lineIds: [], reason: null, tenders: [{ mode: null, amount: null }] });

/** The refunds and credit entered, in total. */
export const settledOf = (f: ReturnForm) => round2((f.tenders ?? []).reduce((s, t) => s + (t?.amount ?? 0), 0));

/** Server field errors next to the fields (`invoiceLineIds` → the line table, `tenders[0].mode` → tenders). Returns false so the message shows too. */
export function applyReturnErrors(form: FormInstance<ReturnForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const fields = error.errors
    .map((e) => ({ raw: (e.field ?? '').replace(/^return\./i, '').replace(/\[.*$/, ''), message: e.message }))
    .map((e) => ({ name: FIELDS[e.raw.charAt(0).toLowerCase() + e.raw.slice(1)], message: e.message }))
    .filter((e): e is { name: string; message: string } => !!e.name)
    .map((e) => ({ name: e.name as never, errors: [e.message] }));
  form.setFields(fields);
  return false;
}
