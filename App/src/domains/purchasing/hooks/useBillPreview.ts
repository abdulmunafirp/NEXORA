import { Form, type FormInstance } from 'antd';
import { useEffect, useState, type Dispatch, type SetStateAction } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import { toPreviewInput, type BillForm } from '../components/billInput';
import type { BillInput, BillPreview } from '../models/purchasingModels';
import { billService } from '../services/purchasingService';

const DEBOUNCE_MS = 400;

export interface PreviewState {
  readonly preview: BillPreview | null;
  /** Form row of each preview line (rows without a category are not sent). */
  readonly indexes: readonly number[];
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY: PreviewState = { preview: null, indexes: [], error: null, loading: false };

interface PreviewRequest {
  readonly input: BillInput;
  readonly indexes: readonly number[];
}

/** Asks the server for weights, GST and totals; a superseded (aborted) answer is ignored. */
async function load(request: PreviewRequest, signal: AbortSignal, setState: Dispatch<SetStateAction<PreviewState>>) {
  setState((s) => ({ ...s, loading: true }));
  try {
    const preview = await billService.preview(request.input, signal);
    if (!signal.aborted) setState({ preview, indexes: request.indexes, error: null, loading: false });
  } catch (error) {
    if (signal.aborted) return;
    logger.warn('Supplier bill preview failed.', { error: describeError(error) });
    setState((s) => ({ ...s, error: describeError(error), loading: false }));
  }
}

/**
 * The server preview of the drawer's values (SupplierBills.md §1.11: the browser never computes a figure), debounced while
 * the user types. Nothing is asked before a branch and a line with a category exist.
 */
export function useBillPreview(form: FormInstance<BillForm>, enabled: boolean): PreviewState {
  const values = Form.useWatch((v: BillForm) => v, { form, preserve: true });
  const request = values ? toPreviewInput(values) : null;
  const key = enabled && request?.input.unitId && request.indexes.length > 0 ? JSON.stringify(request) : '';
  const [state, setState] = useState<PreviewState>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => void load(JSON.parse(key) as PreviewRequest, controller.signal, setState), DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [key]);
  return key ? state : EMPTY;
}
