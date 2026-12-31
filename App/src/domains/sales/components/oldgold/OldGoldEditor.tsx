import { Button, Form, Input, Popconfirm, Skeleton, Space } from 'antd';
import type { FormInstance } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useOldGoldActions } from '../../hooks/useOldGoldActions';
import { useOldGoldPreview } from '../../hooks/useOldGoldPreview';
import { OldGoldPermissions, type OldGoldReceipt } from '../../models/oldGoldModels';
import type { BranchOption } from '../../models/salesModels';
import { oldGoldService } from '../../services/oldGoldService';
import { OldGoldPreviewBlock } from './OldGoldFigures';
import { OldGoldHeaderFields } from './OldGoldHeaderFields';
import { OldGoldLines } from './OldGoldLines';
import type { OldGoldForm } from './oldGoldForm';

interface EditorProps {
  readonly form: FormInstance<OldGoldForm>;
  readonly branches: readonly BranchOption[];
  readonly current: OldGoldReceipt | null;
  readonly onSaved: (r: OldGoldReceipt) => void;
  readonly onClose: () => void;
}

/** The branch's options (locations, accounts, categories, purities, deduction) and the customer's open Custom orders. */
function useOldGoldOptions(form: FormInstance<OldGoldForm>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const customerId = Form.useWatch('customerId', form) as string | null | undefined;
  const mode = Form.useWatch('customerMode', form) as string | undefined;
  const customer = mode === 'customer' ? customerId ?? null : null;
  return useAsyncData((signal) => (unitId ? oldGoldService.form(unitId, customer, signal) : Promise.resolve(null)), [unitId, customer]);
}

function Footer({ form, current, onSaved, onClose }: Omit<EditorProps, 'branches'>) {
  const { save, post, cancel, busy } = useOldGoldActions(form, current, onSaved);
  const canPost = usePermissions().has(OldGoldPermissions.post);
  return (
    <div className="flex flex-wrap items-center justify-end gap-3 border-t border-line pt-4">
      <Space wrap>
        <Button onClick={onClose}>Close</Button>
        {current && <Popconfirm title={`Cancel draft ${current.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel draft</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {canPost && <Popconfirm title="Post the receipt at today's rate?" onConfirm={() => void post()}><Button type="primary" loading={busy}>Post receipt</Button></Popconfirm>}
      </Space>
    </div>
  );
}

/** The New old-gold receipt screen (OldGoldExchange.md §1.2): seller, settlement, the lines, the server's figures and a note. */
export function OldGoldEditor({ form, branches, current, onSaved, onClose }: EditorProps) {
  const options = useOldGoldOptions(form);
  const preview = useOldGoldPreview(form, current);
  const loaded = options.state.data ?? null;
  if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      <OldGoldHeaderFields form={form} branches={branches} options={loaded} current={current} />
      {loaded ? <OldGoldLines form={form} options={loaded} figures={preview.state.data?.lines ?? []} /> : <Skeleton active />}
      <OldGoldPreviewBlock {...preview} />
      <Form.Item name="note" label="Note"><Input.TextArea rows={2} maxLength={500} showCount /></Form.Item>
      <Footer form={form} current={current} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
