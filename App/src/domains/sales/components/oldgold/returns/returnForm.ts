import type { FormInstance } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import type { OldGoldReturn, OldGoldReturnInput, OldGoldReturnMode } from '../../../models/oldGoldReturnModels';
import type { AdvanceMode } from '../../../models/salesModels';

/** A lot given back as entered. */
export interface ReturnLineForm {
  readonly lotId?: string | null;
  readonly grossWeight?: number | null;
}

/** The Return balance screen. */
export interface ReturnForm {
  readonly unitId?: string | null;
  readonly customerId?: string | null;
  readonly metalId?: string | null;
  readonly fineWeight?: number | null;
  readonly mode?: OldGoldReturnMode | null;
  readonly paymentMode?: AdvanceMode | null;
  readonly bankAccountId?: string | null;
  readonly paymentReference?: string | null;
  readonly note?: string | null;
  readonly lines?: readonly ReturnLineForm[];
}

const text = (value: string | null | undefined) => value?.trim() || null;

/** The input the server takes: the payment only for Cash / Bank (cash always by the Cash mode), the lots only for Gold. */
export function toReturnInput(f: ReturnForm): OldGoldReturnInput {
  const gold = f.mode === 'Gold';
  const bank = f.mode === 'Bank' ? f.paymentMode ?? null : null;
  const payment = f.mode === 'Cash' ? 'Cash' : bank;
  return {
    unitId: f.unitId ?? null, customerId: f.customerId ?? null, metalId: f.metalId ?? null, fineWeight: f.fineWeight ?? null, mode: f.mode ?? null,
    paymentMode: payment, bankAccountId: gold ? null : f.bankAccountId ?? null, paymentReference: f.mode === 'Bank' ? text(f.paymentReference) : null,
    note: text(f.note), lines: gold ? (f.lines ?? []).map((l) => ({ lotId: l?.lotId ?? null, grossWeight: l?.grossWeight ?? null })) : [],
  };
}

export const fromReturn = (r: OldGoldReturn): ReturnForm => ({
  unitId: r.unitId, customerId: r.customerId, metalId: r.metalId, fineWeight: r.fineWeight, mode: r.mode, paymentMode: r.paymentMode,
  bankAccountId: r.bankAccountId, paymentReference: r.paymentReference, note: r.note,
  lines: r.lines.map((l) => ({ lotId: l.lotId, grossWeight: l.grossWeight })),
});

/** A new return of the branch: paid in cash, no lot yet. */
export const newReturn = (unitId: string | null): ReturnForm => ({ unitId, mode: 'Cash', paymentMode: 'Cash', lines: [{}] });

/** Enough entered for the server's figures: branch, customer, metal, a fine weight and (Gold) a lot and weight on every line. */
export function previewableReturn(f: ReturnForm): boolean {
  const base = !!f.unitId && !!f.customerId && !!f.metalId && (f.fineWeight ?? 0) > 0 && !!f.mode;
  if (!base || f.mode !== 'Gold') return base;
  const lines = f.lines ?? [];
  return lines.length > 0 && lines.every((l) => !!l?.lotId && (l.grossWeight ?? 0) > 0);
}

const FIELDS: ReadonlySet<string> = new Set(['unitId', 'customerId', 'metalId', 'fineWeight', 'mode', 'paymentMode', 'bankAccountId', 'paymentReference', 'note']);

const fieldName = (raw: string) => {
  const name = raw.replace(/^return\./i, '').replace(/[[.].*$/, '');
  const camel = name.charAt(0).toLowerCase() + name.slice(1);
  return FIELDS.has(camel) ? camel : null;
};

/** Server field errors next to the fields; lot errors stay in the message. Returns false so the message shows too. */
export function applyReturnErrors(form: FormInstance<ReturnForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const fields = error.errors
    .map((e) => ({ name: fieldName(e.field ?? ''), message: e.message }))
    .filter((e): e is { name: string; message: string } => !!e.name)
    .map((e) => ({ name: e.name as never, errors: [e.message] }));
  form.setFields(fields);
  return false;
}
