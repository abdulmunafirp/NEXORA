import { useEffect, useState } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import type { PricePreview, PricePreviewRequest } from '../models/salesModels';
import { pricingService } from '../services/salesService';

const DEBOUNCE_MS = 400;

export interface PreviewState {
  readonly preview: PricePreview | null;
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY: PreviewState = { preview: null, error: null, loading: false };

/**
 * The live summary of the New order drawer from the price engine (the browser never computes a value), debounced while the user types.
 * `request` null = nothing to price yet.
 */
export function usePricePreview(request: PricePreviewRequest | null): PreviewState {
  const key = request ? JSON.stringify(request) : '';
  const [state, setState] = useState<PreviewState>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      setState((s) => ({ ...s, loading: true }));
      pricingService.preview(JSON.parse(key) as PricePreviewRequest, controller.signal).then(
        (preview) => { if (!controller.signal.aborted) setState({ preview, error: null, loading: false }); },
        (error: unknown) => {
          if (controller.signal.aborted) return;
          logger.warn('Sales price preview failed.', { error: describeError(error) });
          setState({ preview: null, error: describeError(error), loading: false });
        },
      );
    }, DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [key]);
  return key ? state : EMPTY;
}
