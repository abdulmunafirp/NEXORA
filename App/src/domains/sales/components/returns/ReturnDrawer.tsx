import { Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { InvoicePermissions } from '../../models/invoiceModels';
import { ReturnPermissions, type SalesReturn } from '../../models/returnModels';
import { salesReturnService } from '../../services/returnService';
import { ReturnEditor } from './ReturnEditor';
import { fromReturn, newReturn, type ReturnForm } from './returnForm';
import { ReturnInvoicePicker } from './ReturnInvoicePicker';
import { ReturnView } from './ReturnView';

interface ReturnDrawerProps {
  readonly returnId: string | null;
  /** A new return of this invoice (Return… on the invoice detail); null = pick the invoice first. */
  readonly invoiceId?: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

/** The return (none when new), the invoice it takes lines from and that invoice's returnable lines; the form follows whichever loads. */
function useReturnDrawerData(returnId: string | null, from: string | null, form: FormInstance<ReturnForm>) {
  const [picked, setPicked] = useState<string | null>(from);
  const current = useAsyncData((signal) => (returnId ? salesReturnService.get(returnId, signal) : Promise.resolve(null)), [returnId]);
  const value = current.state.data ?? null;
  const invoiceId = value?.invoiceId ?? picked;
  const invoice = useAsyncData((signal) => (invoiceId ? salesReturnService.returnable(invoiceId, signal) : Promise.resolve(null)), [invoiceId]);
  useEffect(() => {
    if (value) form.setFieldsValue(fromReturn(value));
    else if (picked) form.setFieldsValue(newReturn(picked));
  }, [form, value, picked]);
  return { current, value, invoice, invoiceId, setPicked };
}

/** A sales return / GST credit note: the New sales return screen while a draft the user may change, the detail view otherwise. */
export function ReturnDrawer({ returnId, invoiceId: from = null, onClose, onChanged, onOpen }: ReturnDrawerProps) {
  const [form] = Form.useForm<ReturnForm>();
  const { current, value, invoice, invoiceId, setPicked } = useReturnDrawerData(returnId, from, form);
  const { has } = usePermissions();
  const saved = (r: SalesReturn) => { onChanged(); if (r.id !== returnId) onOpen(r.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !has(ReturnPermissions.create))) return <ReturnView value={value} onSaved={saved} />;
    if (!invoiceId && has(InvoicePermissions.view)) return <ReturnInvoicePicker onPick={setPicked} />;
    if (!invoiceId) return <div className="text-ink-muted">Start a return from the invoice&apos;s detail (Sales → Invoices).</div>;
    if (invoice.state.phase === 'failed') return <LoadError error={invoice.state.error} onRetry={() => void invoice.reload()} />;
    const loaded = invoice.state.data;
    if ((returnId && !value) || !loaded) return <Skeleton active />;
    return <ReturnEditor form={form} invoice={loaded} current={value} onSaved={saved} onClose={onClose} />;
  };
  const invoiceNumber = invoice.state.data?.invoiceNumber;
  const title = value ? `Return ${value.number ?? value.draftRef}` : `New sales return${invoiceNumber ? ` of ${invoiceNumber}` : ''}`;
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>{body()}</Drawer>;
}
