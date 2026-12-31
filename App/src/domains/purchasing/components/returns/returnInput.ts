import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { AppError } from '@/shared/errors/AppError';
import type { PurchaseReturn, ReturnableBill, ReturnInput, ReturnLineInput } from '../../models/returnModels';

/** A bill line on the return grid (form values): returned or not, gross from the lot or tag numbers, amount (blank = proportional). */
export interface ReturnLineForm {
  readonly selected?: boolean;
  readonly grossWeight?: number | null;
  readonly tagNumbers?: readonly string[];
  readonly amount?: number | null;
}

export interface ReturnForm {
  readonly returnDate?: Dayjs | null;
  readonly reason?: string | null;
  readonly roundOff?: number | null;
  /** By bill line id. */
  readonly lines?: Readonly<Record<string, ReturnLineForm>>;
}

const date = (value: Dayjs | null | undefined) => (value ? value.format('YYYY-MM-DD') : null);

function toLine(billLineId: string, line: ReturnLineForm): ReturnLineInput {
  const tags = (line.tagNumbers ?? []).map((t) => t.trim()).filter((t) => t.length > 0);
  return { billLineId, grossWeight: tags.length > 0 ? null : line.grossWeight ?? null, tagNumbers: tags, amount: line.amount ?? null };
}

/** The form as the API input: only the lines ticked *Return*. */
export function toReturnInput(billId: string, form: ReturnForm): ReturnInput {
  const lines = Object.entries(form.lines ?? {}).filter(([, l]) => l.selected).map(([lineId, l]) => toLine(lineId, l));
  return { billId, returnDate: date(form.returnDate), reason: form.reason?.trim() || null, roundOff: form.roundOff ?? null, lines };
}

/** A new return: today (company date), nothing ticked. */
export const newReturn = (bill: ReturnableBill): ReturnForm => ({ returnDate: dayjs(bill.today), roundOff: 0, lines: {} });

/** A saved draft back into the form. */
export function fromReturn(r: PurchaseReturn): ReturnForm {
  const lines: Record<string, ReturnLineForm> = {};
  r.lines.forEach((l) => {
    lines[l.billLineId] = { selected: true, grossWeight: l.tagNumbers.length > 0 ? null : l.grossWeight, tagNumbers: [...l.tagNumbers], amount: l.amount };
  });
  return { returnDate: dayjs(r.returnDate), reason: r.reason, roundOff: r.roundOff, lines };
}

/** Shows server validation errors next to the header fields (line errors stay in the message). Returns false so the message is also shown. */
export function applyReturnFieldErrors(form: FormInstance<ReturnForm>, error: unknown): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const header = new Set(['returnDate', 'reason', 'roundOff']);
  const fields = error.errors
    .map((e) => ({ name: (e.field ?? '').replace(/^return\./i, ''), errors: [e.message] }))
    .map((f) => ({ ...f, name: f.name.charAt(0).toLowerCase() + f.name.slice(1) }))
    .filter((f) => header.has(f.name));
  form.setFields(fields.map((f) => ({ name: f.name as never, errors: f.errors })));
  return false;
}
