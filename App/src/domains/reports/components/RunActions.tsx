import { DatabaseOutlined, ShopOutlined, SyncOutlined } from '@ant-design/icons';
import { Button, Input, Modal, Space, Typography } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { RebuildReasonLimits, type ProjectionStatus } from '../models/projectionModels';
import { projectionService } from '../services/projectionService';

/**
 * Reconcile now and Rebuild (reports.projection.rebuild only; the page shows this component only with that permission).
 * Both need a live company; the server also checks the full-company data scope and answers 403 / 409 / 503 as needed.
 */
export function RunActions({ status, onStarted }: { readonly status: ProjectionStatus; readonly onStarted: () => void }) {
  const { run, busy } = useAction();
  const [rebuild, setRebuild] = useState<RebuildKind | null>(null);
  const live = status.status === 'Live';
  const reconcile = () => void run(() => projectionService.reconcile(), { success: 'Reconciliation started.' }).then((r) => { if (r) onStarted(); });
  return (
    <>
      <Button icon={<SyncOutlined />} disabled={!live || status.lastReconciliation?.status === 'Running'} loading={busy && rebuild === null} onClick={reconcile}>Reconcile now</Button>
      <Button danger icon={<DatabaseOutlined />} disabled={!live} onClick={() => setRebuild('ledger')}>Rebuild</Button>
      <Button danger icon={<ShopOutlined />} disabled={status.operational.status !== 'Live'} onClick={() => setRebuild('operational')}>Rebuild operational data</Button>
      {rebuild && <RebuildDialog kind={rebuild} onClose={() => setRebuild(null)} onStarted={() => { setRebuild(null); onStarted(); }} />}
    </>
  );
}

type RebuildKind = 'ledger' | 'operational';

const REBUILD_TEXT: Readonly<Record<RebuildKind, { readonly title: string; readonly text: string }>> = {
  ledger: {
    title: 'Rebuild reporting data',
    text: 'The company\'s ledger lines, balances and open items are copied again from the Accounting Engine and replace the current reporting data. '
      + 'Reports keep working meanwhile; postings made during the rebuild are kept. The rebuild is audited.',
  },
  operational: {
    title: 'Rebuild operational data',
    text: 'Every posted sales and purchase document and every confirmed order is read again from Sales and Purchasing; rows they no longer have are removed. '
      + 'The operational reports keep working meanwhile; documents posted during the rebuild are kept. The rebuild is audited.',
  },
};

const startRebuild = (kind: RebuildKind, reason: string) => (kind === 'ledger' ? projectionService.rebuild(reason) : projectionService.operationalRebuild(reason));

function RebuildDialog({ kind, onClose, onStarted }: { readonly kind: RebuildKind; readonly onClose: () => void; readonly onStarted: () => void }) {
  const { run, busy } = useAction();
  const [reason, setReason] = useState('');
  const length = reason.trim().length;
  const rebuild = () => void run(() => startRebuild(kind, reason.trim()), { success: 'Rebuild started.' }).then((r) => { if (r) onStarted(); });
  return (
    <Modal title={REBUILD_TEXT[kind].title} open okText="Rebuild" okButtonProps={{ danger: true, disabled: length < RebuildReasonLimits.min || length > RebuildReasonLimits.max, loading: busy }}
      onOk={rebuild} onCancel={onClose} destroyOnHidden>
      <Space direction="vertical" className="w-full">
        <Typography.Paragraph>{REBUILD_TEXT[kind].text}</Typography.Paragraph>
        <Input.TextArea value={reason} onChange={(e) => setReason(e.target.value)} rows={3} maxLength={RebuildReasonLimits.max} showCount
          placeholder={`Reason (at least ${RebuildReasonLimits.min} characters)`} aria-label="Reason" />
      </Space>
    </Modal>
  );
}
