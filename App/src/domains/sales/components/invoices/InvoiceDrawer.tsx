import { Alert, Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { InvoicePermissions, type SalesInvoice } from '../../models/invoiceModels';
import { salesInvoiceService } from '../../services/invoiceService';
import type { SalesOrder } from '../../models/salesModels';
import { salesFormService, salesOrderService } from '../../services/salesService';
import { fromInvoice, fromOrder, newInvoice, type InvoiceForm } from './invoiceForm';
import { InvoiceEditor } from './InvoiceEditor';
import { InvoiceView } from './InvoiceView';

interface InvoiceDrawerProps {
  readonly invoiceId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
  /** C9b: a new invoice of this order (Invoice order on the order detail). */
  readonly order?: SalesOrder | null;
}

/** The invoice (none when new), its order and the drawer options; the form follows whichever loads. */
function useInvoiceDrawerData(invoiceId: string | null, form: FormInstance<InvoiceForm>, from: SalesOrder | null) {
  const current = useAsyncData((signal) => (invoiceId ? salesInvoiceService.get(invoiceId, signal) : Promise.resolve(null)), [invoiceId]);
  const options = useAsyncData((signal) => salesFormService.options(signal), []);
  const value = current.state.data ?? null;
  const orderId = value?.status === 'Draft' ? value.orderId : null;
  const draftOrder = useAsyncData((signal) => (orderId ? salesOrderService.get(orderId, signal) : Promise.resolve(null)), [orderId]);
  const loaded = options.state.data ?? null;
  useEffect(() => {
    if (!loaded) return;
    if (value) form.setFieldsValue(fromInvoice(value));
    else form.setFieldsValue(from ? fromOrder(from) : newInvoice(loaded));
  }, [form, value, loaded, from]);
  return { current, options, value, loaded, order: from ?? draftOrder.state.data ?? null };
}

/** A sales invoice (SalesInvoices.md §5): the New sale invoice screen while a draft the user may change, the detail view otherwise. */
export function InvoiceDrawer({ invoiceId, onClose, onChanged, onOpen, order: from = null }: InvoiceDrawerProps) {
  const [form] = Form.useForm<InvoiceForm>();
  const { current, options, value, loaded, order } = useInvoiceDrawerData(invoiceId, form, from);
  const canCreate = usePermissions().has(InvoicePermissions.create);
  const saved = (i: SalesInvoice) => { onChanged(); if (i.id !== invoiceId) onOpen(i.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canCreate)) return <InvoiceView value={value} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((invoiceId && !value) || !loaded) return <Skeleton active />;
    return (
      <>
        {value?.rejectionReason && <Alert type="warning" showIcon className="mb-3" message="Returned to draft" description={value.rejectionReason} />}
        <InvoiceEditor form={form} options={loaded} current={value} onSaved={saved} onClose={onClose} order={order} />
      </>
    );
  };
  const newTitle = from ? `Invoice order ${from.number ?? ''}` : 'New sale invoice';
  const title = value ? `Invoice ${value.number ?? value.draftRef}` : newTitle;
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>{body()}</Drawer>;
}
