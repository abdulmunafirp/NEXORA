import { Button, Form, Popconfirm, Typography } from 'antd';
import type { FormInstance } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useInvoiceActions } from '../../hooks/useInvoiceActions';
import { useInvoicePreview } from '../../hooks/useInvoicePreview';
import { InvoicePermissions, type SalesInvoice } from '../../models/invoiceModels';
import type { SalesFormOptions, SalesOrder } from '../../models/salesModels';
import { InvoiceCustomerFields } from './InvoiceCustomerFields';
import { toPreviewInput, type InvoiceForm } from './invoiceForm';
import { InvoiceItems } from './InvoiceItems';
import { InvoiceTotals } from './InvoiceTotals';
import { OldGoldBlock } from './OldGoldBlock';
import { TagScanner } from './TagScanner';
import { TenderList } from './TenderList';

interface EditorProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly options: SalesFormOptions;
  readonly current: SalesInvoice | null;
  readonly onSaved: (i: SalesInvoice) => void;
  readonly onClose: () => void;
  /** C9b: the order invoiced (new invoice from the order, or the draft's order). */
  readonly order: SalesOrder | null;
}

/** Cancel draft, Save draft and Post invoice (sales.invoice.post). */
function EditorActions({ form, current, onSaved, onClose }: Omit<EditorProps, 'options' | 'order'>) {
  const { save, post, cancel, busy } = useInvoiceActions(form, current, onSaved);
  const canPost = usePermissions().has(InvoicePermissions.post);
  return (
    <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-4">
      <Button onClick={onClose}>Close</Button>
      {current && <Popconfirm title="Cancel this draft and release its pieces?" onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel draft</Button></Popconfirm>}
      <Button onClick={() => void save()} loading={busy}>Save draft</Button>
      {canPost && (
        <Popconfirm title="Post the invoice? It is numbered, the pieces are sold and it can no longer change." onConfirm={() => void post()}>
          <Button type="primary" loading={busy}>Post invoice</Button>
        </Popconfirm>
      )}
    </div>
  );
}

/**
 * The New sale invoice screen (client screen): customer, tag scan per item, rate / discount with their keys, totals from the preview, payment.
 * C9b: an order's invoice carries its lines (reserved pieces, repairs; made pieces are scanned) and adjusts its advance.
 */
export function InvoiceEditor({ form, options, current, onSaved, onClose, order }: EditorProps) {
  const values = Form.useWatch([], { form, preserve: true }) as InvoiceForm | undefined;
  const preview = useInvoicePreview(values ? toPreviewInput(values) : null, current?.id ?? null);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-3">
      <InvoiceCustomerFields form={form} options={options} current={current} order={order} />
      <Typography.Text strong>Items</Typography.Text>
      <TagScanner form={form} invoiceId={current?.id ?? null} order={order} />
      <InvoiceItems options={options} lines={preview.preview?.lines ?? []} />
      <InvoiceTotals state={preview} />
      <OldGoldBlock form={form} preview={preview.preview} prefillOrderId={!current && order ? order.id : null} />
      <div className="rounded-lg border border-line p-4">
        <Typography.Text strong>Payment</Typography.Text>
        <TenderList form={form} total={preview.preview?.total ?? null} canCredit={options.canCredit === true} oldGold={preview.preview?.oldGold ?? null} />
      </div>
      <EditorActions form={form} current={current} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
