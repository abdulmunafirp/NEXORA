import { Form, Input, Modal, Typography } from 'antd';
import { formatAmount } from '../../models/amountFormat';
import { ApprovalLimits, type ApprovalInstance } from '../../models/approvalModels';

export type Decision = 'approve' | 'reject';

interface DecisionDialogProps {
  readonly instance: ApprovalInstance;
  readonly decision: Decision;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (comment: string | null) => void;
}

/** Approve (comment optional) or reject (comment of 5–1000 characters required) the level waiting for the caller. */
export function DecisionDialog({ instance, decision, busy, onCancel, onConfirm }: DecisionDialogProps) {
  const [form] = Form.useForm<{ comment?: string }>();
  const rejecting = decision === 'reject';
  const rules = rejecting ? [{ required: true, whitespace: true, min: ApprovalLimits.commentMin, message: `Explain the rejection (at least ${ApprovalLimits.commentMin} characters).` }] : [];
  return (
    <Modal open title={`${rejecting ? 'Reject' : 'Approve'} ${instance.summary.reference}`} okText={rejecting ? 'Reject' : 'Approve'} okButtonProps={{ danger: rejecting }}
      onOk={() => form.submit()} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">
        {formatAmount(instance.amount)} {instance.currencyCode} · level {instance.currentLevel} of {instance.levelCount}
        {rejecting ? ' · the journal becomes Rejected (final); the submitter can copy it.' : ''}
      </Typography.Paragraph>
      <Form form={form} layout="vertical" preserve={false} onFinish={(v) => onConfirm(v.comment?.trim() || null)}>
        <Form.Item name="comment" label={rejecting ? 'Comment' : 'Comment (optional)'} rules={rules}>
          <Input.TextArea rows={3} maxLength={ApprovalLimits.comment} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
