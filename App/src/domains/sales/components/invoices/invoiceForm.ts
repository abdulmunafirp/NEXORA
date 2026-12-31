import type { FormInstance } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import { APPROVAL_REASON_LABELS, isMoneyMode, type SalesInvoice, type SalesInvoiceInput, type TenderMode } from '../../models/invoiceModels';
import type { SalesFormOptions, SalesOrder } from '../../models/salesModels';
import { text } from '../orderForm';

/** One item of the New sale invoice drawer: the scanned tag and the counter's changes (rate with the key, discount with the key). */
export interface InvoiceItemForm {
  readonly tagNo?: string | null;
  readonly rate?: number | null;
  readonly discount?: number | null;
  readonly stoneValue?: number | null;
  readonly description?: string | null;
  /** C9b: the order line the piece (or repair, without a tag) sells. */
  readonly orderLineId?: string | null;
}

export interface TenderForm {
  readonly mode?: TenderMode | null;
  readonly amount?: number | null;
  readonly bankAccountId?: string | null;
  readonly reference?: string | null;
  /** Advance tenders: the AR number of the customer's open advance. */
  readonly advanceNumber?: string | null;
}

export type CustomerMode = 'walkIn' | 'customer';

export interface InvoiceForm {
  readonly unitId?: string | null;
  readonly customerMode?: CustomerMode;
  readonly customerId?: string | null;
  readonly walkInName?: string | null;
  readonly walkInMobile?: string | null;
  readonly lines?: readonly InvoiceItemForm[];
  readonly tenders?: readonly TenderForm[];
  /** C9b: the order invoiced. */
  readonly orderId?: string | null;
  /** C14b: the old gold applied (Old gold block): metal and fine weight. */
  readonly oldGoldMetalId?: string | null;
  readonly oldGoldFine?: number | null;
}

export const INVOICE_HEADER_FIELDS = ['unitId', 'customerId', 'walkInName', 'walkInMobile'] as const;

const num = (value: number | null | undefined) => (value === undefined ? null : value);

export const toInvoiceInput = (f: InvoiceForm): SalesInvoiceInput => ({
  unitId: f.unitId ?? null,
  customerId: f.customerMode === 'customer' ? f.customerId ?? null : null,
  walkInName: f.customerMode === 'customer' ? null : text(f.walkInName),
  walkInMobile: f.customerMode === 'customer' ? null : text(f.walkInMobile),
  lines: (f.lines ?? []).map((l) => ({
    tagNo: text(l.tagNo), rate: num(l.rate), discount: num(l.discount), stoneValue: num(l.stoneValue), description: text(l.description), orderLineId: l.orderLineId ?? null,
  })),
  tenders: (f.tenders ?? []).filter((t) => (t.amount ?? 0) > 0).map((t) => ({
    mode: t.mode ?? null, amount: num(t.amount), bankAccountId: isMoneyMode(t.mode) ? t.bankAccountId ?? null : null, reference: text(t.reference),
    advanceNumber: t.mode === 'Advance' ? t.advanceNumber ?? null : null,
  })),
  orderId: f.orderId ?? null,
  oldGold: f.customerMode === 'customer' && f.oldGoldMetalId && (f.oldGoldFine ?? 0) > 0 ? { metalId: f.oldGoldMetalId, fineWeight: f.oldGoldFine ?? 0 } : null,
});

/** The input the preview can price: items with a tag or an order line (tenders and the walk-in name are not needed yet). */
export const toPreviewInput = (f: InvoiceForm): SalesInvoiceInput | null => {
  const input = toInvoiceInput(f);
  const lines = input.lines.filter((l) => l.tagNo || l.orderLineId);
  if (!input.unitId || lines.length === 0 || (f.customerMode === 'customer' && !input.customerId)) return null;
  return { ...input, lines, tenders: [] };
};

const oldGoldOf = (i: SalesInvoice) => i.tenders.find((t) => t.mode === 'OldGold');
const enteredTenders = (i: SalesInvoice) => i.tenders.filter((t) => t.mode !== 'OldGold');

export const fromInvoice = (i: SalesInvoice): InvoiceForm => ({
  unitId: i.unitId, customerMode: i.isWalkIn ? 'walkIn' : 'customer', customerId: i.isWalkIn ? null : i.customerId, walkInName: i.walkInName,
  walkInMobile: i.walkInMobile,
  lines: i.lines.map((l) => ({
    tagNo: l.tagNo, rate: l.rateSource === 'Override' ? l.rate : null, discount: l.discount || null, stoneValue: l.stones || null, description: l.description,
    orderLineId: l.orderLineId,
  })),
  tenders: enteredTenders(i).length > 0
    ? enteredTenders(i).map((t) => ({ mode: t.mode, amount: t.amount, bankAccountId: t.bankAccountId, reference: t.reference, advanceNumber: t.advanceNumber }))
    : [{ mode: 'Cash' }],
  orderId: i.orderId,
  oldGoldMetalId: oldGoldOf(i)?.oldGoldMetalId ?? null,
  oldGoldFine: oldGoldOf(i)?.oldGoldFine ?? null,
});

/**
 * C9b: a new invoice of an order – its branch and customer; the lines not yet invoiced of a Stock Reservation (their reserved pieces) or a
 * Repair order (service lines); a custom order's made pieces are scanned. The advance held is adjusted first.
 */
export const fromOrder = (o: SalesOrder): InvoiceForm => ({
  unitId: o.unitId, customerMode: 'customer', customerId: o.customerId, orderId: o.id,
  lines: o.orderType === 'Custom' ? [] : o.lines.filter((l) => !l.invoicedInvoiceId)
    .map((l) => ({ tagNo: o.orderType === 'Repair' ? null : l.tagNo, description: l.description, orderLineId: l.id })),
  tenders: o.advanceHeld > 0 ? [{ mode: 'Advance' }, { mode: 'Cash' }] : [{ mode: 'Cash' }],
});

export const newInvoice = (options: SalesFormOptions): InvoiceForm => ({
  unitId: options.branches.length === 1 ? options.branches[0]?.id ?? null : null, customerMode: 'walkIn', lines: [], tenders: [{ mode: 'Cash' }],
});

/** Server field errors next to the header fields (`invoice.walkInName` → walkInName). Returns false so the message is also shown. */
export function applyInvoiceErrors(form: FormInstance<InvoiceForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const known = new Set<string>(INVOICE_HEADER_FIELDS);
  const fields = error.errors
    .map((e) => (e.field ?? '').replace(/^invoice\./i, ''))
    .map((name, i) => ({ name: name.charAt(0).toLowerCase() + name.slice(1), errors: [error.errors[i]?.message ?? ''] }))
    .filter((f) => known.has(f.name));
  form.setFields(fields.map((f) => ({ name: f.name as never, errors: f.errors })));
  return false;
}

/** "Discount above the limit, Rate changed beyond the tolerance". */
export const approvalText = (reasons: readonly string[] | string | null) =>
  (typeof reasons === 'string' ? reasons.split(',') : reasons ?? []).map((r) => APPROVAL_REASON_LABELS[r.trim()] ?? r.trim()).filter(Boolean).join(', ');
