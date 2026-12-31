import { Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { MoneyDocument, MoneyKind } from '../../hooks/useMoneyActions';
import { ReceiptPermissions, type CustomerReceipt, type CustomerRefund } from '../../models/receiptModels';
import { customerReceiptService, customerRefundService } from '../../services/receiptService';
import { salesFormService } from '../../services/salesService';
import { MoneyEditor } from './MoneyEditor';
import { MoneyView } from './MoneyView';
import { fromReceipt, fromRefund, newMoney, type MoneyForm } from './receiptForm';

interface MoneyDrawerProps {
  readonly kind: MoneyKind;
  readonly id: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

const load = (kind: MoneyKind, id: string, signal: AbortSignal): Promise<MoneyDocument> =>
  (kind === 'receipt' ? customerReceiptService.get(id, signal) : customerRefundService.get(id, signal));

/** The document (none when new) and the drawer options; the form follows whichever loads. */
function useMoneyDrawerData(kind: MoneyKind, id: string | null, form: FormInstance<MoneyForm>) {
  const current = useAsyncData((signal) => (id ? load(kind, id, signal) : Promise.resolve(null)), [kind, id]);
  const options = useAsyncData((signal) => salesFormService.options(signal), []);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  useEffect(() => {
    if (!loaded) return;
    if (!value) form.setFieldsValue(newMoney(loaded));
    else form.setFieldsValue(kind === 'receipt' ? fromReceipt(value as CustomerReceipt) : fromRefund(value as CustomerRefund));
  }, [form, value, loaded, kind]);
  return { current, options, value, loaded };
}

/** A customer receipt or refund: the editor while it is a draft the user may change, the detail view otherwise. */
export function MoneyDrawer({ kind, id, onClose, onChanged, onOpen }: MoneyDrawerProps) {
  const [form] = Form.useForm<MoneyForm>();
  const { current, options, value, loaded } = useMoneyDrawerData(kind, id, form);
  const canEdit = usePermissions().has(kind === 'receipt' ? ReceiptPermissions.create : ReceiptPermissions.refund);
  const saved = (d: MoneyDocument) => { onChanged(); if (d.id !== id) onOpen(d.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canEdit)) return <MoneyView value={value} kind={kind} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((id && !value) || !loaded) return <Skeleton active />;
    return <MoneyEditor kind={kind} form={form} options={loaded} current={value} onSaved={saved} onClose={onClose} />;
  };
  const noun = kind === 'receipt' ? 'receipt' : 'refund';
  const title = value ? `${kind === 'receipt' ? 'Receipt' : 'Refund'} ${value.number ?? value.draftRef}` : `New ${noun}`;
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>{body()}</Drawer>;
}
