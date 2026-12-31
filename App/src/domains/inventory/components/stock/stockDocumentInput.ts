import dayjs, { type Dayjs } from 'dayjs';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import type { LineDirection, StockDocument, StockDocumentInput, StockFormOptions, StockLineInput, StockOption } from '../../models/stockModels';
import type { LineMode, StockDocumentConfig } from './documentTypes';
import type { LineForm } from './StockLineFields';

/** Select options of masters: code — name (categories under their main category). */
export const toOptions = (items: readonly StockOption[]) => items.map((o) => ({ value: o.id, label: `${o.code} — ${categoryPath(o)}` }));

/** Stockable locations of the branch (never karigar or in-transit). */
export const locationOptions = (options: StockFormOptions) =>
  toOptions(options.locations.filter((l) => l.flag && l.kind !== 'Karigar' && l.kind !== 'InTransit'));

/** Which fields a line of the mode shows. */
export function lineShape(mode: LineMode, direction: LineDirection): 'issue' | 'new' | 'tagging' {
  if (mode === 'tagging') return 'tagging';
  if (mode === 'transfer' || direction === 'Out') return 'issue';
  return 'new';
}

/** Direction choice of an adjustment line: out, a new item in, or weight into an existing lot. */
export type LineChoice = 'Out' | 'In' | 'InLot';

export interface DocumentForm {
  readonly unitId: string;
  readonly documentDate: Dayjs | null;
  readonly reason: string | null;
  readonly note: string | null;
  readonly targetLocationId: string | null;
  readonly sourceLocationId: string | null;
  readonly sourceLotId: string | null;
  readonly lines: readonly (LineForm & { readonly choice?: LineChoice })[];
}

export const DEFAULT_DIRECTION: Readonly<Record<string, LineChoice>> = { receipt: 'In', tagging: 'In', transfer: 'Out', adjustment: 'Out', melt: 'Out', count: 'Out' };

/** The direction of a line: Out, or In for both In choices; without a choice the line's own or the mode's default. */
export function lineDirection(choice: LineChoice | undefined, own: LineDirection | undefined, mode: LineMode): LineDirection {
  if (choice) return choice === 'Out' ? 'Out' : 'In';
  return own ?? (DEFAULT_DIRECTION[mode] === 'Out' ? 'Out' : 'In');
}

/** The choice shown for a saved line. */
function choiceOf(line: { readonly direction: LineDirection; readonly lotId?: string | null }): LineChoice {
  if (line.direction === 'Out') return 'Out';
  return line.lotId ? 'InLot' : 'In';
}

/** The API body of the form; melt output lines are the In lines, an "into lot" choice is an In line with a lot. */
export function toInput(values: DocumentForm, config: StockDocumentConfig): StockDocumentInput {
  const lines: StockLineInput[] = (values.lines ?? []).map(({ choice, ...line }) => ({
    ...line, direction: lineDirection(choice, line.direction, config.lineMode), huid: line.huid?.trim().toUpperCase() || null,
  }));
  return {
    unitId: values.unitId, documentDate: values.documentDate ? values.documentDate.format('YYYY-MM-DD') : null, reason: values.reason?.trim() || null,
    note: values.note?.trim() || null, targetLocationId: values.targetLocationId ?? null, sourceLocationId: values.sourceLocationId ?? null,
    sourceLotId: values.sourceLotId ?? null, lines,
  };
}

/** The form values of a saved draft. */
export function fromDocument(document: StockDocument): DocumentForm {
  return {
    unitId: document.unitId, documentDate: dayjs(document.documentDate), reason: document.reason, note: document.note, targetLocationId: document.targetLocationId,
    sourceLocationId: document.sourceLocationId, sourceLotId: document.sourceLotId,
    lines: document.lines.map((l) => ({ ...l, choice: choiceOf(l), kind: l.pieceId || l.description ? 'Piece' : 'Lot' })),
  };
}
