import { Form, type FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { previewableReturn, toReturnInput, type ReturnForm } from '../components/oldgold/returns/returnForm';
import type { OldGoldReturn } from '../models/oldGoldReturnModels';
import { oldGoldReturnService } from '../services/oldGoldReturnService';

/** The input as JSON once it has not changed for 400 ms (no request per keystroke); null while not previewable. */
function useSettledInput(form: FormInstance<ReturnForm>): string | null {
  const values = (Form.useWatch([], form) ?? {}) as ReturnForm;
  const key = previewableReturn(values) ? JSON.stringify(toReturnInput(values)) : null;
  const [settled, setSettled] = useState(key);
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(key), 400);
    return () => window.clearTimeout(timer);
  }, [key]);
  return settled;
}

/** The server's figures of the return (the browser never prices it): the balance, the fine rate and amount, or the lots' fine. */
export function useOldGoldReturnPreview(form: FormInstance<ReturnForm>, current: OldGoldReturn | null) {
  const input = useSettledInput(form);
  return useAsyncData(
    (signal) => (input ? oldGoldReturnService.preview(JSON.parse(input) as ReturnType<typeof toReturnInput>, current?.id ?? null, signal) : Promise.resolve(null)),
    [input, current?.id]);
}
