import { CheckCircleTwoTone, CloseCircleTwoTone } from '@ant-design/icons';
import { Form, Input, List, Modal, Typography } from 'antd';
import { brandColors } from '@/shared/theme/theme';
import type { BulkApprovalReport } from '../../hooks/useApprovalDecisions';
import { formatAmount } from '../../models/amountFormat';
import { ApprovalLimits, type ApprovalInstance } from '../../models/approvalModels';

interface BulkApproveDialogProps {
  readonly instances: readonly ApprovalInstance[];
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (comment: string | null) => void;
}

/** Confirms the approval of the selected items (one optional comment for all of them). */
export function BulkApproveDialog({ instances, busy, onCancel, onConfirm }: BulkApproveDialogProps) {
  const [form] = Form.useForm<{ comment?: string }>();
  const total = instances.reduce((sum, i) => sum + i.amount, 0);
  const currencies = [...new Set(instances.map((i) => i.currencyCode))].join(', ');
  return (
    <Modal open title={`Approve ${instances.length} selected`} okText={`Approve ${instances.length}`} onOk={() => form.submit()} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">
        Each item is approved on its own, at its current level, with the same checks as a single approval. Items that cannot be approved are listed afterwards; the others are not affected.
        {' '}Total {formatAmount(total)} {currencies}.
      </Typography.Paragraph>
      <Form form={form} layout="vertical" preserve={false} onFinish={(v) => onConfirm(v.comment?.trim() || null)}>
        <Form.Item name="comment" label="Comment for all items (optional)">
          <Input.TextArea rows={3} maxLength={ApprovalLimits.comment} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/** Which items were approved and which failed, with the reason of each failure. */
export function BulkApprovalResultDialog({ report, onClose }: { readonly report: BulkApprovalReport; readonly onClose: () => void }) {
  const references = new Map(report.instances.map((i) => [i.id, i.summary.reference]));
  const { approvedCount, failedCount, items } = report.result;
  return (
    <Modal open title="Bulk approval result" onOk={onClose} onCancel={onClose} cancelButtonProps={{ className: 'hidden' }} okText="Close" destroyOnHidden>
      <Typography.Paragraph>{approvedCount} approved, {failedCount} failed.</Typography.Paragraph>
      <List size="small" bordered dataSource={[...items]} rowKey={(o) => o.instanceId}
        renderItem={(o) => (
          <List.Item>
            <span className="flex items-start gap-2">
              {o.approved ? <CheckCircleTwoTone twoToneColor={brandColors.success} /> : <CloseCircleTwoTone twoToneColor={brandColors.error} />}
              <span><b>{references.get(o.instanceId) ?? o.instanceId}</b> – {o.approved ? `approved (${o.status === 'Approved' ? 'final' : 'next level'})` : o.message}</span>
            </span>
          </List.Item>
        )} />
    </Modal>
  );
}
