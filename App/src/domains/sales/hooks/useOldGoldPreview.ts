import { Form, type FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { previewable, toOldGoldInput, type OldGoldForm } from '../components/oldgold/oldGoldForm';
import type { OldGoldReceipt } from '../models/oldGoldModels';
import { oldGoldService } from '../services/oldGoldService';

/** The input as JSON once it has not changed for 400 ms (no request per keystroke); null while not previewable. */
function useSettledInput(form: FormInstance<OldGoldForm>): string | null {
  const values = (Form.useWatch([], form) ?? {}) as OldGoldForm;
  const key = previewable(values) ? JSON.stringify(toOldGoldInput(values)) : null;
  const [settled, setSettled] = useState(key);
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(key), 400);
    return () => window.clearTimeout(timer);
  }, [key]);
  return settled;
}

/** The server's figures of what is entered (the browser never prices old gold): fine weight, deduction, the fine rate and the value. */
export function useOldGoldPreview(form: FormInstance<OldGoldForm>, current: OldGoldReceipt | null) {
  const input = useSettledInput(form);
  return useAsyncData(
    (signal) => (input ? oldGoldService.preview(JSON.parse(input) as ReturnType<typeof toOldGoldInput>, current?.id ?? null, signal) : Promise.resolve(null)),
    [input, current?.id]);
}
