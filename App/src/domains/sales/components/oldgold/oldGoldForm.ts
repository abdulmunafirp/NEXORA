import type { FormInstance } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import type { OldGoldLineInput, OldGoldReceipt, OldGoldReceiptInput, OldGoldSettlement } from '../../models/oldGoldModels';
import type { AdvanceMode } from '../../models/salesModels';

export type OldGoldCustomerMode = 'walkIn' | 'customer';

/** One line of old gold as entered on the drawer. */
export interface OldGoldLineForm {
  readonly categoryId?: string | null;
  readonly purityId?: string | null;
  readonly description?: string | null;
  readonly pieces?: number | null;
  readonly grossWeight?: number | null;
  readonly lessWeight?: number | null;
  readonly testedPurityPercent?: number | null;
  readonly deductionPercent?: number | null;
}

/** The New old-gold receipt screen. */
export interface OldGoldForm {
  readonly unitId?: string | null;
  readonly customerMode?: OldGoldCustomerMode;
  readonly customerId?: string | null;
  readonly walkInName?: string | null;
  readonly walkInMobile?: string | null;
  readonly settlement?: OldGoldSettlement | null;
  readonly orderId?: string | null;
  readonly locationId?: string | null;
  readonly paymentMode?: AdvanceMode | null;
  readonly bankAccountId?: string | null;
  readonly paymentReference?: string | null;
  readonly note?: string | null;
  readonly lines?: readonly OldGoldLineForm[];
}

const text = (value: string | null | undefined) => value?.trim() || null;

const toLine = (l: OldGoldLineForm): OldGoldLineInput => ({
  categoryId: l.categoryId ?? null, purityId: l.purityId ?? null, description: text(l.description), pieces: l.pieces ?? null,
  grossWeight: l.grossWeight ?? null, lessWeight: l.lessWeight ?? null, testedPurityPercent: l.testedPurityPercent ?? null, deductionPercent: l.deductionPercent ?? null,
});

/** The input the server takes: a walk-in has no customer id; the payment only for PayOut, the order only for MetalCredit. */
export function toOldGoldInput(f: OldGoldForm): OldGoldReceiptInput {
  const walkIn = (f.customerMode ?? 'walkIn') === 'walkIn';
  const payOut = f.settlement === 'PayOut';
  return {
    unitId: f.unitId ?? null, customerId: walkIn ? null : f.customerId ?? null,
    walkInName: walkIn ? text(f.walkInName) : null, walkInMobile: walkIn ? text(f.walkInMobile) : null,
    settlement: f.settlement ?? null, orderId: !payOut ? f.orderId ?? null : null, locationId: f.locationId ?? null,
    paymentMode: payOut ? f.paymentMode ?? null : null, bankAccountId: payOut ? f.bankAccountId ?? null : null,
    paymentReference: payOut ? text(f.paymentReference) : null, note: text(f.note), lines: (f.lines ?? []).map(toLine),
  };
}

export const fromOldGold = (r: OldGoldReceipt): OldGoldForm => ({
  unitId: r.unitId, customerMode: r.isWalkIn ? 'walkIn' : 'customer', customerId: r.isWalkIn ? null : r.customerId,
  walkInName: r.walkInName, walkInMobile: r.walkInMobile, settlement: r.settlement, orderId: r.orderId, locationId: r.locationId,
  paymentMode: r.paymentMode, bankAccountId: r.bankAccountId, paymentReference: r.paymentReference, note: r.note,
  lines: r.lines.map((l) => ({
    categoryId: l.categoryId, purityId: l.purityId, description: l.description, pieces: l.pieces, grossWeight: l.grossWeight,
    lessWeight: l.lessWeight, testedPurityPercent: l.testedPurityPercent, deductionPercent: l.deductionPercent,
  })),
});

/** A new receipt of the branch: walk-in, paid out in cash, one empty line. */
export const newOldGold = (unitId: string | null): OldGoldForm => ({
  unitId, customerMode: 'walkIn', settlement: 'PayOut', paymentMode: 'Cash', lines: [{ pieces: 1, lessWeight: 0 }],
});

/** Enough entered for the server's figures: branch, location and a category and gross weight on every line. */
export function previewable(f: OldGoldForm): boolean {
  const lines = f.lines ?? [];
  return !!f.unitId && !!f.locationId && lines.length > 0 && lines.every((l) => !!l?.categoryId && (l.grossWeight ?? 0) > 0);
}

const FIELDS: Readonly<Record<string, string>> = {
  unitId: 'unitId', customerId: 'customerId', walkInName: 'walkInName', walkInMobile: 'walkInMobile', settlement: 'settlement', orderId: 'orderId',
  locationId: 'locationId', paymentMode: 'paymentMode', bankAccountId: 'bankAccountId', paymentReference: 'paymentReference', note: 'note', lines: 'lines',
};

const fieldName = (raw: string) => FIELDS[raw.charAt(0).toLowerCase() + raw.slice(1)];

/** Server field errors next to the fields (`receipt.lines[0].grossWeight` → the lines). Returns false so the message shows too. */
export function applyOldGoldErrors(form: FormInstance<OldGoldForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const fields = error.errors
    .map((e) => ({ name: fieldName((e.field ?? '').replace(/^receipt\./i, '').replace(/[[.].*$/, '')), message: e.message }))
    .filter((e): e is { name: string; message: string } => !!e.name && e.name !== 'lines')
    .map((e) => ({ name: e.name as never, errors: [e.message] }));
  form.setFields(fields);
  return false;
}
