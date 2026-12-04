import { Form, Input, Modal, Typography } from 'antd';
import { JournalLimits, type Journal } from '../../models/journalModels';

interface CancelJournalDialogProps {
  readonly journal: Journal;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (reason: string | null) => void;
}

/** Cancels a draft (reason optional) or an approved journal (reason required); cancelled journals are final. */
export function CancelJournalDialog({ journal, busy, onCancel, onConfirm }: CancelJournalDialogProps) {
  const [form] = Form.useForm<{ reason?: string }>();
  const required = journal.status === 'Approved';
  return (
    <Modal open title={`Cancel ${journal.number ?? journal.draftNumber}`} okText="Cancel journal" okButtonProps={{ danger: true }} cancelText="Keep"
      onOk={() => form.submit()} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">A cancelled journal cannot be changed or submitted again; use Copy to start a new one.</Typography.Paragraph>
      <Form form={form} layout="vertical" preserve={false} onFinish={(values) => onConfirm(values.reason?.trim() || null)}>
        <Form.Item name="reason" label={required ? 'Reason' : 'Reason (optional)'} rules={required ? [{ required: true, whitespace: true, message: 'Cancelling an approved journal needs a reason.' }] : []}>
          <Input.TextArea rows={3} maxLength={JournalLimits.reason} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
