import { CheckOutlined, CloseOutlined } from '@ant-design/icons';
import { Button, Drawer, Skeleton, Space } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useJournal } from '../../hooks/useJournalData';
import type { ApprovalInstance } from '../../models/approvalModels';
import { JournalReadOnly } from '../journals/JournalReadOnly';
import type { Decision } from './DecisionDialog';

interface ApprovalJournalDrawerProps {
  readonly instance: ApprovalInstance;
  readonly onClose: () => void;
  /** Approve / Reject from the details view; omitted when the caller cannot decide this item (the API checks again). */
  readonly onDecide?: ((instance: ApprovalInstance, decision: Decision) => void) | undefined;
}

/** Approve and Reject buttons of the details view (same dialog and checks as the row icons). */
function DecisionButtons({ instance, onDecide }: { readonly instance: ApprovalInstance; readonly onDecide: (instance: ApprovalInstance, decision: Decision) => void }) {
  return (
    <Space>
      <Button danger icon={<CloseOutlined />} onClick={() => onDecide(instance, 'reject')}>Reject</Button>
      <Button type="primary" icon={<CheckOutlined />} onClick={() => onDecide(instance, 'approve')}>Approve</Button>
    </Space>
  );
}

/** The journal of an approval, read-only with lines, totals and the approval trail (ApprovalWorkflow.md §1.5). */
export function ApprovalJournalDrawer({ instance, onClose, onDecide }: ApprovalJournalDrawerProps) {
  const size = useDrawerSize(1100);
  const { state, reload } = useJournal(instance.transactionId);
  const body = () => {
    if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <JournalReadOnly journal={state.data} />;
  };
  const decidable = onDecide && instance.status === 'Pending';
  return (
    <Drawer open title={`${instance.transactionTypeName} ${instance.summary.reference}`} onClose={onClose} size={size} destroyOnHidden
      extra={decidable ? <DecisionButtons instance={instance} onDecide={onDecide} /> : undefined}>
      {body()}
    </Drawer>
  );
}
