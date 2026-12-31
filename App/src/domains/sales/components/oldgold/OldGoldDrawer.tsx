import { Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { OldGoldPermissions, type OldGoldReceipt } from '../../models/oldGoldModels';
import { oldGoldService } from '../../services/oldGoldService';
import { salesFormService } from '../../services/salesService';
import { OldGoldEditor } from './OldGoldEditor';
import { fromOldGold, newOldGold, type OldGoldForm } from './oldGoldForm';
import { OldGoldView } from './OldGoldView';

interface OldGoldDrawerProps {
  readonly receiptId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

/** The receipt (none when new) and the user's branches; the form follows whichever loads. */
function useOldGoldDrawerData(receiptId: string | null, form: FormInstance<OldGoldForm>) {
  const current = useAsyncData((signal) => (receiptId ? oldGoldService.get(receiptId, signal) : Promise.resolve(null)), [receiptId]);
  const options = useAsyncData((signal) => salesFormService.options(signal), []);
  const value = current.state.data ?? null;
  const branches = options.state.data?.branches ?? null;
  useEffect(() => {
    if (value) form.setFieldsValue(fromOldGold(value));
    else if (!receiptId && branches) form.setFieldsValue(newOldGold(branches.length === 1 ? branches[0]?.id ?? null : null));
  }, [form, value, receiptId, branches]);
  return { current, options, value, branches };
}

/** An old-gold receipt: the New old-gold receipt screen while a draft the user may change, the detail view otherwise. */
export function OldGoldDrawer({ receiptId, onClose, onChanged, onOpen }: OldGoldDrawerProps) {
  const [form] = Form.useForm<OldGoldForm>();
  const { current, options, value, branches } = useOldGoldDrawerData(receiptId, form);
  const { has } = usePermissions();
  const saved = (r: OldGoldReceipt) => { onChanged(); if (r.id !== receiptId) onOpen(r.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !has(OldGoldPermissions.create))) return <OldGoldView value={value} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((receiptId && !value) || !branches) return <Skeleton active />;
    return <OldGoldEditor form={form} branches={branches} current={value} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `Old gold ${value.number ?? value.draftRef}` : 'New old-gold receipt';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>{body()}</Drawer>;
}
