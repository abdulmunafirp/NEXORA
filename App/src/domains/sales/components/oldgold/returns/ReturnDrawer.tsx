import { Drawer, Form, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { OldGoldPermissions } from '../../../models/oldGoldModels';
import type { OldGoldReturn } from '../../../models/oldGoldReturnModels';
import { oldGoldReturnService } from '../../../services/oldGoldReturnService';
import { salesFormService } from '../../../services/salesService';
import { ReturnEditor } from './ReturnEditor';
import { fromReturn, newReturn, type ReturnForm } from './returnForm';
import { ReturnView } from './ReturnView';

interface ReturnDrawerProps {
  readonly returnId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

/** The return (none when new) and the user's branches; the form follows whichever loads. */
function useReturnDrawerData(returnId: string | null, form: FormInstance<ReturnForm>) {
  const current = useAsyncData((signal) => (returnId ? oldGoldReturnService.get(returnId, signal) : Promise.resolve(null)), [returnId]);
  const options = useAsyncData((signal) => salesFormService.options(signal), []);
  const value = current.state.data ?? null;
  const branches = options.state.data?.branches ?? null;
  useEffect(() => {
    if (value) form.setFieldsValue(fromReturn(value));
    else if (!returnId && branches) form.setFieldsValue(newReturn(branches.length === 1 ? branches[0]?.id ?? null : null));
  }, [form, value, returnId, branches]);
  return { current, options, value, branches };
}

/** A balance return: the Return balance screen while a draft the user may change, the detail view otherwise. */
export function ReturnDrawer({ returnId, onClose, onChanged, onOpen }: ReturnDrawerProps) {
  const [form] = Form.useForm<ReturnForm>();
  const { current, options, value, branches } = useReturnDrawerData(returnId, form);
  const { has } = usePermissions();
  const saved = (r: OldGoldReturn) => { onChanged(); if (r.id !== returnId) onOpen(r.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !has(OldGoldPermissions.returnBalance))) return <ReturnView value={value} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((returnId && !value) || !branches) return <Skeleton active />;
    return <ReturnEditor form={form} branches={branches} current={value} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `Balance return ${value.number ?? value.draftRef}` : 'Return balance';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1000)} destroyOnHidden>{body()}</Drawer>;
}
