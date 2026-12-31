import { Drawer, Form, Skeleton } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { ReturnPermissions, type PurchaseReturn } from '../../models/returnModels';
import { returnService } from '../../services/returnService';
import { BillPicker } from './BillPicker';
import { PurchaseReturnView } from './PurchaseReturnView';
import { ReturnEditor } from './ReturnEditor';
import { fromReturn, newReturn, type ReturnForm } from './returnInput';

interface PurchaseReturnDrawerProps {
  /** An existing return, or null for a new one. */
  readonly returnId: string | null;
  /** The bill of a new return (from the bill view); null = choose it here. */
  readonly billId?: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (returnId: string) => void;
}

/** The return (none when new) and what its bill can still return (its own lines excluded while it is a draft). */
function useReturnDrawerData(returnId: string | null, billId: string | null) {
  const current = useAsyncData((signal) => (returnId ? returnService.get(returnId, signal) : Promise.resolve(null)), [returnId]);
  const bill = current.state.data?.billId ?? billId;
  const returnable = useAsyncData((signal) => (bill ? returnService.returnable(bill, signal) : Promise.resolve(null)), [bill, current.state.data?.rowVersion]);
  return { current, returnable, bill };
}

/** A purchase return: the bill picker for a new one, the editor while it is a draft the user may change, the read-only view otherwise. */
export function PurchaseReturnDrawer({ returnId, billId = null, onClose, onChanged, onOpen }: PurchaseReturnDrawerProps) {
  const [form] = Form.useForm<ReturnForm>();
  const [chosen, setChosen] = useState<string | null>(billId);
  const { current, returnable, bill } = useReturnDrawerData(returnId, chosen);
  const value = current.state.data ?? null;
  const loaded = returnable.state.data ?? null;
  const canCreate = usePermissions().has(ReturnPermissions.create);
  useEffect(() => {
    if (!loaded) return;
    form.setFieldsValue(value ? fromReturn(value) : newReturn(loaded));
  }, [form, value, loaded]);
  const saved = (r: PurchaseReturn) => { onChanged(); if (r.id !== returnId) onOpen(r.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canCreate)) return <PurchaseReturnView value={value} onChanged={saved} />;
    if (!returnId && !bill) return <BillPicker onChoose={setChosen} />;
    if (returnable.state.phase === 'failed') return <LoadError error={returnable.state.error} onRetry={() => void returnable.reload()} />;
    if ((returnId && !value) || !loaded) return <Skeleton active />;
    return <ReturnEditor form={form} bill={loaded} current={value} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `Purchase return ${value.number ?? value.draftRef}` : 'New purchase return';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1200)} destroyOnHidden>{body()}</Drawer>;
}
