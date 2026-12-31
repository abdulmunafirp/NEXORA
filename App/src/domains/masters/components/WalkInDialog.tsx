import { Form, Modal, Select, Typography } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import { usePartyBranches, usePartyFormOptions } from '../hooks/usePartyMasterData';
import type { PartyMaster } from '../models/partyMasterModels';
import { partyMasterService } from '../services/partyMasterService';

interface WalkInValues {
  readonly receivableAccountId: string;
  readonly unitId?: string | null;
}

interface WalkInDialogProps {
  readonly onClose: () => void;
  readonly onCreated: (party: PartyMaster) => void;
}

/** Branch choice: offered when the user may list branches; otherwise the walk-in is company-wide. */
function BranchField() {
  const branches = usePartyBranches();
  const options = (branches.state.data ?? []).filter((b) => !b.isCompany).map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }));
  if (branches.state.phase === 'loaded' && !branches.state.data) return <Typography.Paragraph type="secondary">The walk-in customer is created for the whole company.</Typography.Paragraph>;
  return (
    <Form.Item name="unitId" label="Branch" extra="Empty = the company-wide walk-in customer (WALKIN); a branch gets WALKIN-{branch code}.">
      <Select allowClear showSearch optionFilterProp="label" options={options} loading={branches.state.phase === 'loading'} placeholder="Whole company" />
    </Form.Item>
  );
}

/** Creates the walk-in customer of the company or of a branch (PartyMaster.md §1.7): consumer, category RETAIL, no credit. */
export function WalkInDialog({ onClose, onCreated }: WalkInDialogProps) {
  const [form] = Form.useForm<WalkInValues>();
  const options = usePartyFormOptions();
  const { run, busy } = useAction();
  const accounts = (options.state.data?.controlAccounts ?? []).filter((a) => a.controlKind === 'Receivable').map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }));
  const create = (values: WalkInValues) => void run(() => partyMasterService.createWalkIn(values.unitId ?? null, values.receivableAccountId), { success: 'Walk-in customer created.' })
    .then((p) => p && onCreated(p));
  return (
    <Modal open title="Create walk-in customer" okText="Create" onOk={() => form.submit()} onCancel={onClose} confirmLoading={busy} destroyOnHidden>
      {options.state.phase === 'failed' && <LoadError error={options.state.error} onRetry={() => void options.reload()} />}
      <Typography.Paragraph>The default customer of counter sales. Name, category and receivable account can be changed later; it cannot be deactivated or given credit, KYC or a GSTIN.</Typography.Paragraph>
      <Form form={form} layout="vertical" onFinish={create} disabled={busy}>
        <Form.Item name="receivableAccountId" label="Receivable account" rules={[{ required: true, message: 'Choose the receivable account.' }]}>
          <Select showSearch optionFilterProp="label" options={accounts} loading={options.state.phase === 'loading'} notFoundContent="No receivable control account in the chart" />
        </Form.Item>
        <BranchField />
      </Form>
    </Modal>
  );
}
