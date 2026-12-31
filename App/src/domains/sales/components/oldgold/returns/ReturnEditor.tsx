import { Button, Form, Input, Popconfirm, Space } from 'antd';
import type { FormInstance } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useOldGoldReturnActions } from '../../../hooks/useOldGoldReturnActions';
import { useOldGoldReturnPreview } from '../../../hooks/useOldGoldReturnPreview';
import type { OldGoldReturn, OldGoldReturnMode } from '../../../models/oldGoldReturnModels';
import type { BranchOption } from '../../../models/salesModels';
import { oldGoldReturnService } from '../../../services/oldGoldReturnService';
import { ReturnFields } from './ReturnFields';
import { ReturnPreviewBlock } from './ReturnFigures';
import { ReturnLots } from './ReturnLots';
import type { ReturnForm } from './returnForm';

interface EditorProps {
  readonly form: FormInstance<ReturnForm>;
  readonly branches: readonly BranchOption[];
  readonly current: OldGoldReturn | null;
  readonly onSaved: (r: OldGoldReturn) => void;
  readonly onClose: () => void;
}

/** The customer's balances at the branch, the branch's accounts and (metal chosen) its lots. */
function useReturnOptions(form: FormInstance<ReturnForm>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const customerId = Form.useWatch('customerId', form) as string | null | undefined;
  const metalId = (Form.useWatch('metalId', form) as string | null | undefined) ?? null;
  return useAsyncData(
    (signal) => (unitId && customerId ? oldGoldReturnService.form(unitId, customerId, metalId, signal) : Promise.resolve(null)), [unitId, customerId, metalId]);
}

function Footer({ form, current, onSaved, onClose }: Omit<EditorProps, 'branches'>) {
  const { save, post, cancel, busy } = useOldGoldReturnActions(form, current, onSaved);
  return (
    <div className="flex flex-wrap items-center justify-end gap-3 border-t border-line pt-4">
      <Space wrap>
        <Button onClick={onClose}>Close</Button>
        {current && <Popconfirm title={`Cancel draft ${current.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel draft</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        <Popconfirm title="Post the return (cash and bank at today's rate)?" onConfirm={() => void post()}><Button type="primary" loading={busy}>Post return</Button></Popconfirm>
      </Space>
    </div>
  );
}

/** The Return balance screen (OldGoldExchange.md §3): customer, balance, fine weight, mode, payment or lots, the server's figures and a note. */
export function ReturnEditor({ form, branches, current, onSaved, onClose }: EditorProps) {
  const options = useReturnOptions(form);
  const preview = useOldGoldReturnPreview(form, current);
  const mode = Form.useWatch('mode', form) as OldGoldReturnMode | null | undefined;
  if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      <ReturnFields form={form} branches={branches} options={options.state.data ?? null} current={current} />
      {mode === 'Gold' && <ReturnLots lots={options.state.data?.lots ?? []} figures={preview.state.data?.lines ?? []} />}
      <ReturnPreviewBlock {...preview} />
      <Form.Item name="note" label="Note"><Input.TextArea rows={2} maxLength={500} showCount /></Form.Item>
      <Footer form={form} current={current} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
