import { DatePicker, Form, Input, Modal, Skeleton, Typography, type FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useJournalPeriod, useReversalDefaults } from '../../hooks/useJournalData';
import { formatAmount } from '../../models/amountFormat';
import { JournalLimits, type Journal, type ReversalDefaults } from '../../models/journalModels';

interface PostDialogProps {
  readonly journal: Journal;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: () => void;
}

/** Confirms a posting: date, period and the note that the accounting number is assigned now (PostingEngine.md §1.6). */
export function PostJournalDialog({ journal, busy, onCancel, onConfirm }: PostDialogProps) {
  const period = useJournalPeriod(journal.journalDate).state.data;
  const periodText = period?.found ? `${period.name} (${period.status})` : 'checking…';
  return (
    <Modal open title={`Post ${journal.draftNumber}`} okText="Post" onOk={onConfirm} onCancel={onCancel} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph>
        Date {formatAccountingDate(journal.journalDate)} · period {periodText} · {formatAmount(journal.totalDebit)} {journal.currencyCode}
      </Typography.Paragraph>
      <Typography.Paragraph type="secondary">
        The accounting number is assigned now, without gaps. Posted journals cannot be changed; they are corrected by a reversal.
      </Typography.Paragraph>
    </Modal>
  );
}

interface ReverseDialogProps {
  readonly journal: Journal;
  readonly busy: boolean;
  readonly onCancel: () => void;
  readonly onConfirm: (reversalDate: string | null, narration: string | null) => void;
}

interface ReverseValues {
  readonly reversalDate?: Dayjs | null;
  readonly narration?: string;
}

function defaultsHint(defaults: ReversalDefaults): string {
  const rule = defaults.dateRule === 'today' ? 'today' : 'the original journal date';
  const period = defaults.periodFound ? `period ${defaults.periodName} (${defaults.periodStatus})` : 'no financial year covers this date';
  return `Company default: ${rule} – ${period}. The reversal date must be in an Open period.`;
}

/** The form, shown once the defaults are loaded so they are its initial values. */
function ReverseForm({ form, defaults, onFinish }: { readonly form: FormInstance<ReverseValues>; readonly defaults: ReversalDefaults; readonly onFinish: (values: ReverseValues) => void }) {
  return (
    <Form form={form} layout="vertical" preserve={false} onFinish={onFinish} initialValues={{ reversalDate: dayjs(defaults.reversalDate), narration: defaults.narration }}>
      <Form.Item name="reversalDate" label="Reversal date" extra={defaultsHint(defaults)} rules={[{ required: true, message: 'Choose the reversal date.' }]}>
        <DatePicker className="w-full" format={(value) => formatAccountingDate(value.format('YYYY-MM-DD'))} />
      </Form.Item>
      <Form.Item name="narration" label="Narration" rules={[{ required: true, whitespace: true, message: 'Enter the narration.' }]}>
        <Input maxLength={JournalLimits.narration} />
      </Form.Item>
    </Form>
  );
}

/** Reverses a posted journal: date and narration start with the company's defaults (setting accounts.reversal.default-date). */
export function ReverseJournalDialog({ journal, busy, onCancel, onConfirm }: ReverseDialogProps) {
  const [form] = Form.useForm<ReverseValues>();
  const { state, reload } = useReversalDefaults(journal.id);
  const finish = (v: ReverseValues) => onConfirm(v.reversalDate ? v.reversalDate.format('YYYY-MM-DD') : null, v.narration?.trim() || null);
  const body = () => {
    if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 3 }} />;
    return <ReverseForm form={form} defaults={state.data} onFinish={finish} />;
  };
  return (
    <Modal open title={`Reverse ${journal.number}`} okText="Reverse" okButtonProps={{ danger: true, disabled: !state.data }} onOk={() => form.submit()} onCancel={onCancel}
      confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">
        A reversal journal with debit and credit swapped is posted at once with its own number; the original becomes Reversed and both are linked.
      </Typography.Paragraph>
      {body()}
    </Modal>
  );
}
