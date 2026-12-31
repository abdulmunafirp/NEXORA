import { App, type FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyInvoiceErrors, toInvoiceInput, type InvoiceForm } from '../components/invoices/invoiceForm';
import type { SalesInvoice } from '../models/invoiceModels';
import { salesInvoiceService } from '../services/invoiceService';

/**
 * Save draft, Post invoice (= save + post; sent for approval when a discount or rate change is beyond the company's limits) and Cancel draft
 * of the New sale invoice drawer. Every outcome reaches `onSaved` so the drawer shows the invoice as the server has it.
 */
export function useInvoiceActions(form: FormInstance<InvoiceForm>, current: SalesInvoice | null, onSaved: (i: SalesInvoice) => void) {
  const { run, busy } = useAction();
  const { message } = App.useApp();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyInvoiceErrors(form, error);
  const persist = () => {
    const input = toInvoiceInput(form.getFieldsValue(true) as InvoiceForm);
    return current ? salesInvoiceService.update(current, input) : salesInvoiceService.create(input);
  };
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(persist, { success: 'Draft saved; the pieces are held for this invoice.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await valid())) return;
    const saved = await run(persist, { onError });
    if (!saved) return;
    const done = await run(() => salesInvoiceService.post(saved));
    if (done?.status === 'Posted') void message.success(`Invoice ${done.number ?? ''} posted.`);
    if (done?.status === 'PendingApproval') void message.info('The invoice is sent for approval; it is posted once approved.');
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => salesInvoiceService.cancel(current), { success: 'Draft cancelled; the pieces are released.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
