import type { FormInstance } from 'antd';
import type { Dayjs } from 'dayjs';
import { useEffect, useState } from 'react';
import { AppError } from '@/shared/errors/AppError';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';

const DEBOUNCE_MS = 400;

/** A date field as the API's yyyy-MM-dd. */
export const isoDate = (value: Dayjs | null | undefined) => (value ? value.format('YYYY-MM-DD') : null);

/** Blank text as null. */
export const text = (value: string | null | undefined) => value?.trim() || null;

export interface PreviewState<T> {
  readonly preview: T | null;
  readonly error: string | null;
  readonly loading: boolean;
}

const EMPTY = { preview: null, error: null, loading: false };

/**
 * The server preview of a drawer's values (the browser never computes a fine weight, an allowance or a value), debounced while the user
 * types. `input` null = nothing to ask yet.
 */
export function useServerPreview<TInput, T>(input: TInput | null, load: (input: TInput, signal: AbortSignal) => Promise<T>, name: string): PreviewState<T> {
  const key = input ? JSON.stringify(input) : '';
  const [state, setState] = useState<PreviewState<T>>(EMPTY);
  useEffect(() => {
    if (!key) return undefined;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      setState((s) => ({ ...s, loading: true }));
      load(JSON.parse(key) as TInput, controller.signal).then(
        (preview) => { if (!controller.signal.aborted) setState({ preview, error: null, loading: false }); },
        (error: unknown) => {
          if (controller.signal.aborted) return;
          logger.warn(`${name} preview failed.`, { error: describeError(error) });
          setState({ preview: null, error: describeError(error), loading: false });
        },
      );
    }, DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
    // `load` is a stable service function; the key carries the input.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  return key ? state : EMPTY;
}

/**
 * Shows server validation errors next to the header fields (`order.partyId` → partyId). Line errors stay in the message. Returns false so
 * the message is also shown.
 */
export function applyHeaderErrors<T>(form: FormInstance<T>, error: unknown, header: readonly string[]): boolean {
  if (!(error instanceof AppError) || error.kind !== 'validation') return false;
  const known = new Set(header);
  const fields = error.errors
    .map((e) => ({ name: (e.field ?? '').replace(/^(order|document|receipt|settlement)\./i, ''), errors: [e.message] }))
    .map((f) => ({ ...f, name: f.name.charAt(0).toLowerCase() + f.name.slice(1) }))
    .filter((f) => known.has(f.name));
  form.setFields(fields.map((f) => ({ name: f.name as never, errors: f.errors })));
  return false;
}
