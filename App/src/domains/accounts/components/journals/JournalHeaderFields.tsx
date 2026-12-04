import { DatePicker, Input, Select, Tag, Typography } from 'antd';
import dayjs from 'dayjs';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useJournalPeriod, type PeriodLoader } from '../../hooks/useJournalData';
import type { HeaderDraft } from '../../hooks/useJournalEditor';
import { JournalLimits, type JournalBranch } from '../../models/journalModels';

interface JournalHeaderFieldsProps {
  readonly header: HeaderDraft;
  readonly branches: readonly JournalBranch[];
  readonly onChange: (patch: Partial<HeaderDraft>) => void;
  /** Period lookup of the screen (vouchers use their own endpoint); default: the journal form's. */
  readonly loadPeriod?: PeriodLoader;
}

/** The period of the date with its status; a warning when it is not Open (submit would be refused). */
function PeriodHint({ date, loadPeriod }: { readonly date: string; readonly loadPeriod: PeriodLoader | undefined }) {
  const { state } = useJournalPeriod(date, loadPeriod);
  const period = state.data;
  if (!period) return null;
  if (!period.found) return <Tag color="error">No financial year covers this date</Tag>;
  return <Tag color={period.status === 'Open' ? 'success' : 'warning'}>{period.name} · {period.status === 'Open' ? 'Open' : `${period.status} – submit not possible`}</Tag>;
}

/** Date (period shown next to it), branch (the user's units; empty = company level) and narration. */
export function JournalHeaderFields({ header, branches, onChange, loadPeriod }: JournalHeaderFieldsProps) {
  const options = branches.map((b) => ({ value: b.id, label: b.isCompany ? `${b.code} (company level)` : `${b.code} – ${b.name}` }));
  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-[220px_1fr]">
      <label className="flex flex-col gap-1">
        <Typography.Text strong>Date</Typography.Text>
        <DatePicker value={dayjs(header.journalDate)} format={datePattern()} allowClear={false} onChange={(d) => d && onChange({ journalDate: d.format('YYYY-MM-DD') })} />
        <PeriodHint date={header.journalDate} loadPeriod={loadPeriod} />
      </label>
      <label className="flex flex-col gap-1">
        <Typography.Text strong>Branch</Typography.Text>
        <Select value={header.organizationUnitId ?? branches.find((b) => b.isCompany)?.id ?? null} options={options} showSearch optionFilterProp="label"
          onChange={(value: string) => onChange({ organizationUnitId: value })} placeholder="Company level" />
      </label>
      <label className="flex flex-col gap-1 md:col-span-2">
        <Typography.Text strong>Narration</Typography.Text>
        <Input.TextArea rows={2} value={header.narration} maxLength={JournalLimits.narration} showCount onChange={(e) => onChange({ narration: e.target.value })} placeholder="What is this journal for?" />
      </label>
    </div>
  );
}
