import { Form, Input, Modal, Typography } from 'antd';
import { YEAR_REOPEN_REASON_LIMITS, type FinancialYear } from '../../models/calendarModels';

interface YearReopenDialogProps {
  readonly year: FinancialYear;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (reason: string) => void;
}

const REASON_RULES = [
  { required: true, whitespace: true, message: 'Enter the reason.' },
  {
    validator: (_: unknown, value: string | undefined) => (!value?.trim() || value.trim().length >= YEAR_REOPEN_REASON_LIMITS.min
      ? Promise.resolve()
      : Promise.reject(new Error(`At least ${YEAR_REOPEN_REASON_LIMITS.min} characters.`))),
  },
  { max: YEAR_REOPEN_REASON_LIMITS.max, message: `At most ${YEAR_REOPEN_REASON_LIMITS.max} characters.` },
];

/** Re-open year (YearEndClosing.md §1.4): the closing journal is reversed and the year is Open again; a reason is required. */
export function YearReopenDialog({ year, busy, onCancel, onConfirm }: YearReopenDialogProps) {
  const [form] = Form.useForm<{ reason: string }>();
  return (
    <Modal open title={`Re-open year ${year.code}`} okText="Re-open year" onOk={() => form.submit()} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">
        The closing journal{year.closingJournalNumber ? ` ${year.closingJournalNumber}` : ''} is reversed, the opening snapshot of the next year is superseded and
        the year becomes Open again. Only the latest closed year can be re-opened.
      </Typography.Paragraph>
      <Form form={form} layout="vertical" onFinish={(values) => onConfirm(values.reason.trim())} preserve={false}>
        <Form.Item name="reason" label="Reason" rules={REASON_RULES}>
          <Input.TextArea rows={3} maxLength={YEAR_REOPEN_REASON_LIMITS.max} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
