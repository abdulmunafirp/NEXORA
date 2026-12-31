import { useEffect, useState } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import type { SalesInvoiceInput, SalesInvoicePreview } from '../models/invoiceModels';
import { salesInvoiceService } from '../services/invoiceService';

const DEBOUNCE_MS = 400;

export interface InvoicePreviewState {
  readonly preview: SalesInvoicePreview | null;
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY: InvoicePreviewState = { preview: null, error: null, loading: false };

/**
 * The live summary of the New sale invoice drawer from the server price engine (the browser never computes a value; preview, draft and
 * posting run the same pricing), debounced while the user types. `input` null = nothing to price yet.
 */
export function useInvoicePreview(input: SalesInvoiceInput | null, invoiceId: string | null): InvoicePreviewState {
  const key = input ? JSON.stringify({ input, invoiceId }) : '';
  const [state, setState] = useState<InvoicePreviewState>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      setState((s) => ({ ...s, loading: true }));
      const request = JSON.parse(key) as { input: SalesInvoiceInput; invoiceId: string | null };
      salesInvoiceService.preview(request.input, request.invoiceId, controller.signal).then(
        (preview) => { if (!controller.signal.aborted) setState({ preview, error: null, loading: false }); },
        (error: unknown) => {
          if (controller.signal.aborted) return;
          logger.warn('Sales invoice preview failed.', { error: describeError(error) });
          setState({ preview: null, error: describeError(error), loading: false });
        },
      );
    }, DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [key]);
  return key ? state : EMPTY;
}
