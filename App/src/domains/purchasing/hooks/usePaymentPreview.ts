import { Form, type FormInstance } from 'antd';
import { useEffect, useState, type Dispatch, type SetStateAction } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import { toPaymentInput, type PaymentForm } from '../components/paymentInput';
import type { PaymentInput, PaymentPreview } from '../models/paymentModels';
import { paymentService } from '../services/paymentService';

const DEBOUNCE_MS = 400;

export interface PaymentPreviewState {
  readonly preview: PaymentPreview | null;
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY: PaymentPreviewState = { preview: null, error: null, loading: false };

/** Asks the server for the allocations' discounts and the totals; a superseded (aborted) answer is ignored. */
async function load(input: PaymentInput, signal: AbortSignal, setState: Dispatch<SetStateAction<PaymentPreviewState>>) {
  setState((s) => ({ ...s, loading: true }));
  try {
    const preview = await paymentService.preview(input, signal);
    if (!signal.aborted) setState({ preview, error: null, loading: false });
  } catch (error) {
    if (signal.aborted) return;
    logger.warn('Supplier payment preview failed.', { error: describeError(error) });
    setState((s) => ({ ...s, error: describeError(error), loading: false }));
  }
}

/**
 * The server preview of the modal's values (SupplierPayments.md §1.2: the browser never computes a figure), debounced while the
 * user types. Nothing is asked before a branch and a supplier are chosen.
 */
export function usePaymentPreview(form: FormInstance<PaymentForm>, enabled: boolean): PaymentPreviewState {
  const values = Form.useWatch((v: PaymentForm) => v, { form, preserve: true });
  const input = values ? toPaymentInput(values) : null;
  const key = enabled && input?.unitId && input.partyId ? JSON.stringify(input) : '';
  const [state, setState] = useState<PaymentPreviewState>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => void load(JSON.parse(key) as PaymentInput, controller.signal, setState), DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [key]);
  return key ? state : EMPTY;
}
