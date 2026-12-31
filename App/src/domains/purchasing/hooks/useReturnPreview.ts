import { Form, type FormInstance } from 'antd';
import { useEffect, useState, type Dispatch, type SetStateAction } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import { toReturnInput, type ReturnForm } from '../components/returns/returnInput';
import type { ReturnInput, ReturnPreview } from '../models/returnModels';
import { returnService } from '../services/returnService';

const DEBOUNCE_MS = 400;

export interface ReturnPreviewState {
  readonly preview: ReturnPreview | null;
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY: ReturnPreviewState = { preview: null, error: null, loading: false };

/** Asks the server for the amounts, tax shares and totals; a superseded (aborted) answer is ignored. */
async function load(input: ReturnInput, signal: AbortSignal, setState: Dispatch<SetStateAction<ReturnPreviewState>>) {
  setState((s) => ({ ...s, loading: true }));
  try {
    const preview = await returnService.preview(input, signal);
    if (!signal.aborted) setState({ preview, error: null, loading: false });
  } catch (error) {
    if (signal.aborted) return;
    logger.warn('Purchase return preview failed.', { error: describeError(error) });
    setState((s) => ({ ...s, preview: null, error: describeError(error), loading: false }));
  }
}

/**
 * The server preview of the drawer's values (§2.3: the browser never computes an amount or a tax share), debounced while the user
 * types. Nothing is asked before a line is ticked.
 */
export function useReturnPreview(form: FormInstance<ReturnForm>, billId: string): ReturnPreviewState {
  const values = Form.useWatch((v: ReturnForm) => v, { form, preserve: true });
  const input = values ? toReturnInput(billId, values) : null;
  const key = input && input.lines.length > 0 ? JSON.stringify(input) : '';
  const [state, setState] = useState<ReturnPreviewState>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => void load(JSON.parse(key) as ReturnInput, controller.signal, setState), DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [key]);
  return key ? state : EMPTY;
}
