import { Form, Input, Modal, Typography } from 'antd';
import { REOPEN_REASON_LIMITS, type FinancialPeriod } from '../../models/calendarModels';

interface ReopenDialogProps {
  readonly period: FinancialPeriod;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (reason: string) => void;
}

/** Re-opening a closed period needs a reason; it is stored in the period history and the audit log. */
export function ReopenDialog({ period, busy, onCancel, onConfirm }: ReopenDialogProps) {
  const [form] = Form.useForm<{ reason: string }>();
  return (
    <Modal open title={`Re-open ${period.name}`} okText="Re-open" onOk={() => form.submit()} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">Postings into the period become possible again. Later closed periods must be re-opened first.</Typography.Paragraph>
      <Form form={form} layout="vertical" onFinish={(values) => onConfirm(values.reason.trim())} preserve={false}>
        <Form.Item name="reason" label="Reason" rules={[{ required: true, whitespace: true, message: 'Enter the reason.' }, { min: REOPEN_REASON_LIMITS.min, message: `At least ${REOPEN_REASON_LIMITS.min} characters.` }]}>
          <Input.TextArea rows={3} maxLength={REOPEN_REASON_LIMITS.max} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
