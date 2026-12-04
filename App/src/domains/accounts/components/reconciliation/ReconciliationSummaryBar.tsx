import { Card, Statistic } from 'antd';
import { formatAmount } from '../../models/amountFormat';

interface ReconciliationSummaryBarProps {
  readonly book: number;
  readonly uncleared: number;
  readonly adjusted: number;
  readonly statementBalance: number;
  readonly difference: number;
  readonly currencyCode: string;
}

/** Book balance − uncleared = adjusted balance, compared with the statement balance; the difference is red until 0. */
export function ReconciliationSummaryBar({ book, uncleared, adjusted, statementBalance, difference, currencyCode }: ReconciliationSummaryBarProps) {
  const figure = (title: string, value: number, danger = false) => (
    <Card size="small" className="min-w-40 flex-1">
      <Statistic title={title} value={formatAmount(value)} suffix={<span className="text-xs text-ink-muted">{currencyCode}</span>}
        styles={{ content: { fontSize: 18, ...(danger ? { color: 'var(--ant-color-error)' } : {}) } }} />
    </Card>
  );
  return (
    <div className="flex flex-wrap gap-3" aria-live="polite">
      {figure('Book balance', book)}
      {figure('Uncleared', uncleared)}
      {figure('Adjusted balance', adjusted)}
      {figure('Statement balance', statementBalance)}
      {figure('Difference', difference, difference !== 0)}
    </div>
  );
}
