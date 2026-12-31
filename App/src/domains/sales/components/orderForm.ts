import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { AppError } from '@/shared/errors/AppError';
import type {
  AdvanceMode, RateOption, SalesAdvanceInput, SalesFormOptions, SalesOrder, SalesOrderInput, SalesOrderLineInput, SalesOrderType,
} from '../models/salesModels';

/** One item card of the New order drawer. `id` is the saved line (owner of its design photos). */
export interface ItemForm {
  readonly id?: string | null;
  readonly description?: string | null;
  readonly categoryId?: string | null;
  readonly purityId?: string | null;
  readonly estGrossWeight?: number | null;
  readonly estNetWeight?: number | null;
  readonly pieces?: number | null;
  readonly makingValue?: number | null;
  readonly wastagePercent?: number | null;
  readonly stoneDetails?: string | null;
  readonly estStoneValue?: number | null;
  readonly serviceCharge?: number | null;
  readonly customerPiece?: string | null;
  readonly designRef?: string | null;
  readonly tagNo?: string | null;
}

/** An advance: at confirmation (New order drawer) or later (Receive advance). */
export interface AdvanceForm {
  readonly amount?: number | null;
  readonly mode?: AdvanceMode | null;
  readonly bankAccountId?: string | null;
  readonly reference?: string | null;
}

export interface OrderForm {
  readonly unitId?: string | null;
  readonly customerId?: string | null;
  readonly orderType?: SalesOrderType;
  readonly bookingDate?: Dayjs | null;
  readonly promisedDate?: Dayjs | null;
  readonly karigarId?: string | null;
  readonly rateOption?: RateOption;
  readonly note?: string | null;
  readonly lines?: readonly ItemForm[];
  /** Taken at confirmation when an amount is entered (sales.order.advance); never part of the draft. */
  readonly advance?: AdvanceForm;
}

export const HEADER_FIELDS = ['unitId', 'customerId', 'orderType', 'bookingDate', 'promisedDate', 'karigarId', 'rateOption', 'note'] as const;

/** A date field as the API's yyyy-MM-dd. */
export const isoDate = (value: Dayjs | null | undefined) => (value ? value.format('YYYY-MM-DD') : null);

/** Blank text as null. */
export const text = (value: string | null | undefined) => value?.trim() || null;

const num = (value: number | null | undefined) => (value === undefined ? null : value);

export const toLineInput = (l: ItemForm): SalesOrderLineInput => ({
  id: l.id ?? null, description: text(l.description), categoryId: l.categoryId ?? null, purityId: l.purityId ?? null, estGrossWeight: num(l.estGrossWeight),
  estNetWeight: num(l.estNetWeight), pieces: num(l.pieces), makingValue: num(l.makingValue), wastagePercent: num(l.wastagePercent), stoneDetails: text(l.stoneDetails),
  estStoneValue: num(l.estStoneValue), serviceCharge: num(l.serviceCharge), customerPiece: text(l.customerPiece), designRef: text(l.designRef),
  tagNo: text(l.tagNo),
});

/** The advance of the form, or null when no amount is entered. */
export const toAdvance = (a: AdvanceForm | undefined): SalesAdvanceInput | null =>
  (a?.amount ? { amount: a.amount, mode: a.mode ?? null, bankAccountId: a.bankAccountId ?? null, reference: text(a.reference) } : null);

export const toInput = (f: OrderForm): SalesOrderInput => {
  const repair = f.orderType === 'Repair';
  return {
    unitId: f.unitId ?? null, customerId: f.customerId ?? null, orderType: f.orderType ?? 'Custom', bookingDate: isoDate(f.bookingDate),
    promisedDate: isoDate(f.promisedDate), karigarId: f.orderType === 'Repair' || f.orderType === 'StockReservation' ? null : f.karigarId ?? null, rateOption: repair ? 'NotApplicable' : f.rateOption ?? 'Fixed',
    note: text(f.note), lines: (f.lines ?? []).map(toLineInput),
  };
};

export const fromOrder = (o: SalesOrder): OrderForm => ({
  unitId: o.unitId, customerId: o.customerId, orderType: o.orderType, bookingDate: dayjs(o.bookingDate), promisedDate: dayjs(o.promisedDate),
  karigarId: o.karigarId, rateOption: o.rateOption === 'NotApplicable' ? 'Fixed' : o.rateOption, note: o.note,
  lines: o.lines.map((l) => ({
    id: l.id, description: l.description, categoryId: l.categoryId, purityId: l.purityId, estGrossWeight: l.estGrossWeight, estNetWeight: l.estNetWeight,
    pieces: l.pieces, makingValue: l.makingValue, wastagePercent: l.wastagePercent, stoneDetails: l.stoneDetails, estStoneValue: l.estStoneValue,
    serviceCharge: l.serviceCharge, customerPiece: l.customerPiece, designRef: l.designRef, tagNo: l.tagNo,
  })),
});

export const newOrder = (options: SalesFormOptions): OrderForm => ({
  unitId: options.branches.length === 1 ? options.branches[0]?.id ?? null : null, orderType: 'Custom', rateOption: 'Fixed',
  bookingDate: dayjs(options.today), lines: [{ pieces: 1 }],
});

/** A line the price engine can value: category and (weight lines) purity and net weight, or (service lines) the charge. */
export const isPriceable = (l: SalesOrderLineInput) =>
  l.categoryId !== null && ((l.purityId !== null && (l.estNetWeight ?? 0) > 0) || (l.serviceCharge ?? 0) > 0);

/** Server field errors next to the header fields (`order.customerId` → customerId). Returns false so the message is also shown. */
export function applyHeaderErrors(form: FormInstance<OrderForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const known = new Set<string>(HEADER_FIELDS);
  const fields = error.errors
    .map((e) => (e.field ?? '').replace(/^order\./i, ''))
    .map((name, i) => ({ name: name.charAt(0).toLowerCase() + name.slice(1), errors: [error.errors[i]?.message ?? ''] }))
    .filter((f) => known.has(f.name));
  form.setFields(fields.map((f) => ({ name: f.name as never, errors: f.errors })));
  return false;
}
