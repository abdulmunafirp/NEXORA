import { Alert, Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { SalesPermissions, type SalesOrder } from '../models/salesModels';
import { salesFormService, salesOrderService } from '../services/salesService';
import { fromOrder, newOrder, type OrderForm } from './orderForm';
import { OrderEditor } from './OrderEditor';
import { OrderView } from './OrderView';

interface OrderDrawerProps {
  readonly orderId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

/** The order (none when new) and the drawer options; the form follows whichever loads. */
function useOrderDrawerData(orderId: string | null, form: FormInstance<OrderForm>) {
  const current = useAsyncData((signal) => (orderId ? salesOrderService.get(orderId, signal) : Promise.resolve(null)), [orderId]);
  const options = useAsyncData((signal) => salesFormService.options(signal), []);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  useEffect(() => {
    if (loaded) form.setFieldsValue(value ? fromOrder(value) : newOrder(loaded));
  }, [form, value, loaded]);
  return { current, options, value, loaded };
}

/** A sales order (SalesOrders.md §5): the New order form while a draft the user may change, the read-only view otherwise. */
export function OrderDrawer({ orderId, onClose, onChanged, onOpen }: OrderDrawerProps) {
  const [form] = Form.useForm<OrderForm>();
  const { current, options, value, loaded } = useOrderDrawerData(orderId, form);
  const canCreate = usePermissions().has(SalesPermissions.create);
  const saved = (o: SalesOrder) => { onChanged(); if (o.id !== orderId) onOpen(o.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canCreate)) return <OrderView value={value} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((orderId && !value) || !loaded) return <Skeleton active />;
    return (
      <>
        {loaded.categories.length === 0 && <Alert type="warning" showIcon message="No sale category is set up in Inventory." />}
        <OrderEditor form={form} options={loaded} current={value} onSaved={saved} onClose={onClose} />
      </>
    );
  };
  const title = value ? `Order ${value.number ?? value.draftRef}` : 'New order';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1040)} destroyOnHidden>{body()}</Drawer>;
}
