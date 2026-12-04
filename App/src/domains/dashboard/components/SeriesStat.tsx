import { formatAmount } from '@/domains/accounts/models/amountFormat';

interface Props {
  readonly label: string;
  readonly value: number;
  /** Series colour; the dot ties the figure to its marks and serves as the chart legend. */
  readonly color?: string;
  /** Marks drawn as a line rather than a filled shape. */
  readonly line?: boolean;
}

/** A labelled total above a chart: colour key, name and amount (text stays in the text colours). */
export function SeriesStat({ label, value, color, line = false }: Props) {
  return (
    <div className="flex min-w-0 flex-col">
      <span className="flex items-center gap-1.5 text-xs text-ink-muted">
        {color && <span aria-hidden className={line ? 'h-0.5 w-3 rounded' : 'size-2 rounded-full'} style={{ background: color }} />}
        {label}
      </span>
      <span className="text-base font-semibold text-ink tabular-nums">{formatAmount(value)}</span>
    </div>
  );
}
