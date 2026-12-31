import { Button, Form, Input, Popconfirm, Skeleton, Space } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData, type AsyncData } from '@/shared/hooks/useAsyncData';
import { useReturnActions } from '../../hooks/useReturnActions';
import { ReturnPermissions, type ReturnableInvoice, type SalesReturn, type SalesReturnPreview } from '../../models/returnModels';
import { formatMoney } from '../../models/salesModels';
import { salesReturnService } from '../../services/returnService';
import { ReturnFigures, RefundLimits } from './ReturnFigures';
import { ReturnLines } from './ReturnLines';
import { ReturnTenders } from './ReturnTenders';
import { settledOf, type ReturnForm } from './returnForm';

interface EditorProps {
  readonly form: FormInstance<ReturnForm>;
  readonly invoice: ReturnableInvoice;
  readonly current: SalesReturn | null;
  readonly onSaved: (r: SalesReturn) => void;
  readonly onClose: () => void;
}

/** The server's figures of the ticked lines (the browser never prices a return); one tender takes the total. */
function useReturnPreview(form: FormInstance<ReturnForm>, invoiceId: string, current: SalesReturn | null) {
  const lineIds = (Form.useWatch('lineIds', form) ?? []) as string[];
  const key = lineIds.join(',');
  const preview = useAsyncData(
    (signal) => (lineIds.length ? salesReturnService.preview(invoiceId, lineIds, current?.id ?? null, signal) : Promise.resolve(null)),
    [invoiceId, key, current?.id]);
  const total = preview.state.data?.total;
  useEffect(() => {
    const tenders = (form.getFieldValue('tenders') ?? []) as ReturnForm['tenders'];
    if (total !== undefined && tenders?.length === 1) form.setFieldValue(['tenders', 0, 'amount'], total);
  }, [form, total]);
  return preview;
}

/** Settled so far against the credit note total, and the buttons. */
function Footer({ form, current, onSaved, onClose, preview }: Omit<EditorProps, 'invoice'> & { readonly preview: SalesReturnPreview | null }) {
  const { save, post, cancel, busy } = useReturnActions(form, current, onSaved);
  const canPost = usePermissions().has(ReturnPermissions.post);
  const settled = settledOf((Form.useWatch([], form) ?? {}) as ReturnForm);
  const off = preview !== null && settled !== preview.total;
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line pt-4">
      <span className={`tabular-nums ${off ? 'text-red-600' : ''}`}>Settled {formatMoney(settled)}{preview && ` of ${formatMoney(preview.total)}`}</span>
      <Space wrap>
        <Button onClick={onClose}>Close</Button>
        {current && <Popconfirm title={`Cancel draft ${current.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel draft</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {canPost && <Button type="primary" onClick={() => void post()} loading={busy}>Post return</Button>}
      </Space>
    </div>
  );
}

/** The figures and limits of the ticked lines, as the server computes them. */
function PreviewBlock({ state, reload }: { readonly state: AsyncData<SalesReturnPreview | null>; readonly reload: () => Promise<void> }) {
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (state.phase === 'loading' && !state.data) return <Skeleton active paragraph={{ rows: 1 }} />;
  if (!state.data) return null;
  return <div className="flex flex-col gap-2"><ReturnFigures value={state.data} /><RefundLimits preview={state.data} /></div>;
}

/** The New sales return screen (SalesReturnsAndReceipts.md §6): the invoice's lines, the server's figures, the refunds / credit and the reason. */
export function ReturnEditor({ form, invoice, current, onSaved, onClose }: EditorProps) {
  const preview = useReturnPreview(form, invoice.invoiceId, current);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      <Form.Item name="invoiceId" hidden><Input /></Form.Item>
      <ReturnLines invoice={invoice} />
      <PreviewBlock {...preview} />
      <ReturnTenders form={form} unitId={invoice.unitId} creditAllowed={invoice.creditAllowed} />
      <Form.Item name="reason" label="Reason for the return" rules={[{ required: true, min: 3, max: 500, whitespace: true, message: 'Enter the reason (3 to 500 characters).' }]}>
        <Input.TextArea rows={2} maxLength={500} showCount />
      </Form.Item>
      <Footer form={form} current={current} onSaved={onSaved} onClose={onClose} preview={preview.state.data ?? null} />
    </Form>
  );
}
