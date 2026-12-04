import { DatabaseOutlined, SyncOutlined } from '@ant-design/icons';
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
  const [rebuildOpen, setRebuildOpen] = useState(false);
  const live = status.status === 'Live';
  const reconcile = () => void run(() => projectionService.reconcile(), { success: 'Reconciliation started.' }).then((r) => { if (r) onStarted(); });
  return (
    <>
      <Button icon={<SyncOutlined />} disabled={!live || status.lastReconciliation?.status === 'Running'} loading={busy && !rebuildOpen} onClick={reconcile}>Reconcile now</Button>
      <Button danger icon={<DatabaseOutlined />} disabled={!live} onClick={() => setRebuildOpen(true)}>Rebuild</Button>
      {rebuildOpen && <RebuildDialog onClose={() => setRebuildOpen(false)} onStarted={() => { setRebuildOpen(false); onStarted(); }} />}
    </>
  );
}

function RebuildDialog({ onClose, onStarted }: { readonly onClose: () => void; readonly onStarted: () => void }) {
  const { run, busy } = useAction();
  const [reason, setReason] = useState('');
  const length = reason.trim().length;
  const rebuild = () => void run(() => projectionService.rebuild(reason.trim()), { success: 'Rebuild started.' }).then((r) => { if (r) onStarted(); });
  return (
    <Modal title="Rebuild reporting data" open okText="Rebuild" okButtonProps={{ danger: true, disabled: length < RebuildReasonLimits.min || length > RebuildReasonLimits.max, loading: busy }}
      onOk={rebuild} onCancel={onClose} destroyOnHidden>
      <Space direction="vertical" className="w-full">
        <Typography.Paragraph>
          The company&apos;s ledger lines, balances and open items are copied again from the Accounting Engine and replace the current reporting data.
          Reports keep working meanwhile; postings made during the rebuild are kept. The rebuild is audited.
        </Typography.Paragraph>
        <Input.TextArea value={reason} onChange={(e) => setReason(e.target.value)} rows={3} maxLength={RebuildReasonLimits.max} showCount
          placeholder={`Reason (at least ${RebuildReasonLimits.min} characters)`} aria-label="Reason" />
      </Space>
    </Modal>
  );
}
