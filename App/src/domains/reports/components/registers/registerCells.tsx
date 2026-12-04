import { Space, Statistic, Tag, Typography } from 'antd';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatSideAmount } from '../../models/reportFormat';

/** A right-aligned debit / credit amount (blank for zero). */
export function Amount({ value }: { readonly value: number }) {
  return <span className="tabular-nums">{formatSideAmount(value)}</span>;
}

/** A journal number that opens the journal drawer (W3). */
export function JournalLink({ number, journalId, onOpen }: { readonly number: string; readonly journalId: string; readonly onOpen: (journalId: string) => void }) {
  return <Typography.Link onClick={() => onOpen(journalId)}>{number}</Typography.Link>;
}

interface StatusProps {
  readonly status: string;
  readonly reversedByNumber: string | null;
  readonly reversedOn?: string | null;
}

/** Posted (green) or Reversed (red) with the reversing journal's number and date (Z13). */
export function RegisterStatus({ status, reversedByNumber, reversedOn }: StatusProps) {
  if (status !== 'Reversed') return <Tag color="green">Posted</Tag>;
  const by = reversedByNumber ? ` by ${reversedByNumber}` : '';
  const on = reversedOn ? ` on ${formatAccountingDate(reversedOn)}` : '';
  return <Space size={4} wrap><Tag color="red">Reversed</Tag><Typography.Text type="secondary">{`${by}${on}`.trim()}</Typography.Text></Space>;
}

/** Figures above a register (count and totals of the whole filtered range). */
export function Totals({ items }: { readonly items: readonly { readonly title: string; readonly value: number; readonly count?: boolean }[] }) {
  return (
    <Space size="large" wrap>
      {items.map((i) => <Statistic key={i.title} title={i.title} value={i.count ? String(i.value) : formatAmount(i.value)} />)}
    </Space>
  );
}
