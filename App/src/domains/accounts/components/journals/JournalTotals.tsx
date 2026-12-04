import { Typography } from 'antd';
import { formatAmount } from '../../models/amountFormat';

interface JournalTotalsProps {
  readonly debit: number;
  readonly credit: number;
  readonly difference: number;
  readonly count: number;
  readonly currencyCode: string | null;
}

/** Running totals: debits, credits, the difference (red until it is zero) and the number of lines with an account. */
export function JournalTotals({ debit, credit, difference, count, currencyCode }: JournalTotalsProps) {
  const balanced = difference === 0 && debit > 0;
  return (
    <div className="flex flex-wrap items-center justify-end gap-6 rounded-lg bg-canvas px-4 py-3 tabular-nums" aria-live="polite">
      <span><Typography.Text type="secondary">Lines</Typography.Text> {count}</span>
      <span><Typography.Text type="secondary">Debit</Typography.Text> <b>{formatAmount(debit)}</b></span>
      <span><Typography.Text type="secondary">Credit</Typography.Text> <b>{formatAmount(credit)}</b></span>
      <span>
        <Typography.Text type="secondary">Difference</Typography.Text>{' '}
        <Typography.Text type={balanced ? 'success' : 'danger'} strong>{formatAmount(difference)}</Typography.Text>
      </span>
      {currencyCode && <Typography.Text type="secondary">{currencyCode}</Typography.Text>}
    </div>
  );
}
