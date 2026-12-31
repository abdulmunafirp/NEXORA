import { Drawer, Form, Skeleton } from 'antd';
import dayjs from 'dayjs';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useBillDrawerData } from '../hooks/useBillDrawerData';
import { PurchasingPermissions, type BillFormOptions, type SupplierBill } from '../models/purchasingModels';
import { BillEditor } from './BillEditor';
import { fromBill, type BillForm } from './billInput';
import { SupplierBillView } from './SupplierBillView';

interface SupplierBillDrawerProps {
  readonly billId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (billId: string) => void;
}

/** The values of a new bill: the first branch, today (company date) and one empty line. */
const newBill = (options: BillFormOptions): BillForm => ({ unitId: options.branches[0]?.id ?? null, billDate: dayjs(options.today), lines: [{}] });

/** A supplier bill: the editor while it is a draft the user may change, the read-only view otherwise. */
export function SupplierBillDrawer({ billId, onClose, onChanged, onOpen }: SupplierBillDrawerProps) {
  const [form] = Form.useForm<BillForm>();
  const unitId = Form.useWatch<string | null | undefined>('unitId', form);
  const { bill, options, locations } = useBillDrawerData(billId, unitId);
  const current = bill.state.data ?? null;
  const loadedOptions = options.state.data ?? null;
  const canCreate = usePermissions().has(PurchasingPermissions.create);
  useEffect(() => {
    // The form is mounted only once the options are there (the editor renders then).
    if (!loadedOptions) return;
    if (current) form.setFieldsValue(fromBill(current));
    else if (!billId) form.setFieldsValue(newBill(loadedOptions));
  }, [form, current, billId, loadedOptions]);
  const saved = (b: SupplierBill) => { onChanged(); if (b.id !== billId) onOpen(b.id); else void bill.reload(); };
  const body = () => {
    if (bill.state.phase === 'failed') return <LoadError error={bill.state.error} onRetry={() => void bill.reload()} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((billId && !current) || !loadedOptions) return <Skeleton active />;
    if (current && (current.status !== 'Draft' || !canCreate)) return <SupplierBillView bill={current} />;
    return <BillEditor form={form} bill={current} options={loadedOptions} locations={locations.state.data ?? []} onSaved={saved} onClose={onClose} />;
  };
  const title = current ? `Supplier bill ${current.number ?? current.draftRef}` : 'New supplier bill';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1200)} destroyOnHidden>{body()}</Drawer>;
}
