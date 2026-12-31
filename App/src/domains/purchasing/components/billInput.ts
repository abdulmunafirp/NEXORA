import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { AppError } from '@/shared/errors/AppError';
import type { BillInput, BillLineInput, CategoryOption, SupplierBill } from '../models/purchasingModels';

/** A line of the drawer's grid (form values). */
export interface LineForm {
  readonly categoryId?: string | null;
  readonly description?: string | null;
  readonly purityId?: string | null;
  readonly purityPercent?: number | null;
  readonly grossWeight?: number | null;
  readonly stoneWeight?: number | null;
  readonly amount?: number | null;
  readonly useBoardRate?: boolean;
  /** A per-line override kept from a saved bill (no field of its own: the header GST % applies one code to every line). */
  readonly taxCodeId?: string | null;
}

export interface BillForm {
  readonly unitId?: string | null;
  readonly partyId?: string | null;
  readonly supplierBillNo?: string | null;
  readonly billDate?: Dayjs | null;
  readonly dueDate?: Dayjs | null;
  readonly locationId?: string | null;
  readonly roundOff?: number | null;
  readonly taxCodeId?: string | null;
  readonly note?: string | null;
  readonly lines?: readonly LineForm[];
}

const text = (value: string | null | undefined) => value?.trim() || null;
const date = (value: Dayjs | null | undefined) => (value ? value.format('YYYY-MM-DD') : null);

function toLine(line: LineForm): BillLineInput {
  return {
    categoryId: line.categoryId ?? null, description: text(line.description), purityId: line.purityId ?? null, purityPercent: line.purityPercent ?? null,
    grossWeight: line.grossWeight ?? null, stoneWeight: line.stoneWeight ?? null, amount: line.useBoardRate ? null : line.amount ?? null,
    useBoardRate: line.useBoardRate === true, taxCodeId: line.taxCodeId ?? null,
  };
}

/** The API body of the form (the server validates and computes everything). */
export function toBillInput(values: BillForm): BillInput {
  return {
    unitId: values.unitId ?? null, partyId: values.partyId ?? null, supplierBillNo: text(values.supplierBillNo), billDate: date(values.billDate),
    dueDate: date(values.dueDate), locationId: values.locationId ?? null, roundOff: values.roundOff ?? null, taxCodeId: values.taxCodeId ?? null,
    note: text(values.note), lines: (values.lines ?? []).map(toLine),
  };
}

/** The preview body: only lines with a category (an empty new row is not an error yet); `indexes` maps preview lines back to rows. */
export function toPreviewInput(values: BillForm): { readonly input: BillInput; readonly indexes: readonly number[] } {
  const all = toBillInput(values);
  const indexes = all.lines.map((l, i) => (l.categoryId ? i : -1)).filter((i) => i >= 0);
  return { input: { ...all, lines: indexes.map((i) => all.lines[i]!) }, indexes };
}

/** The form values of a saved draft; a line keeps its code only when it differs from the category default. */
export function fromBill(bill: SupplierBill): BillForm {
  return {
    unitId: bill.unitId, partyId: bill.partyId, supplierBillNo: bill.supplierBillNo, billDate: dayjs(bill.billDate), dueDate: dayjs(bill.dueDate),
    locationId: bill.locationId, roundOff: bill.roundOff, taxCodeId: null, note: bill.note,
    lines: bill.lines.map((l) => ({
      categoryId: l.categoryId, description: l.description, purityId: l.purityId, purityPercent: l.purityPercent, grossWeight: l.grossWeight,
      stoneWeight: l.stoneWeight, amount: l.amount, useBoardRate: false, taxCodeId: l.taxCodeId && l.taxCodeId !== l.defaultTaxCodeId ? l.taxCodeId : null,
    })),
  };
}

/** Purity and purity % of a newly chosen category (its defaults; the user may change them). */
export function categoryDefaults(category: CategoryOption | undefined): Partial<LineForm> {
  if (!category) return {};
  return { purityId: category.purityId, purityPercent: category.purityPercent, description: category.name };
}

/** Server field (`Bill.PartyId`, `lines[2].amount`) → form path (`partyId`, ['lines', 2, 'amount']). */
export function toFieldPath(field: string): (string | number)[] {
  const parts = field.replace(/^bill\./i, '').split(/[.[\]]+/).filter((p) => p !== '');
  return parts.map((p) => (/^\d+$/.test(p) ? Number(p) : p.charAt(0).toLowerCase() + p.slice(1)));
}

/**
 * Shows server validation errors next to the drawer's fields. Returns false so the message is also shown: a field the
 * drawer does not display (e.g. a hidden line value) would otherwise hide the reason.
 */
export function applyBillFieldErrors(form: FormInstance<BillForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  form.setFields(error.errors.filter((e) => e.field).map((e) => ({ name: toFieldPath(e.field ?? '') as never, errors: [e.message] })));
  return false;
}
