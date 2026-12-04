import { ArrowDownOutlined, ArrowUpOutlined, MinusOutlined } from '@ant-design/icons';
import { Typography } from 'antd';
import { formatAmount } from '@/domains/accounts/models/amountFormat';

interface Props {
  readonly value: number;
  /** Whether a rise is good news (cash) or bad news (overdue payables); colour follows, the arrow always shows. */
  readonly riseIsGood?: boolean;
  readonly suffix?: string;
}

function tone(value: number, riseIsGood: boolean): 'success' | 'danger' | 'secondary' {
  if (value === 0) return 'secondary';
  return (value > 0) === riseIsGood ? 'success' : 'danger';
}

function Arrow({ value }: { readonly value: number }) {
  if (value > 0) return <ArrowUpOutlined aria-hidden />;
  if (value < 0) return <ArrowDownOutlined aria-hidden />;
  return <MinusOutlined aria-hidden />;
}

/** A signed change with an arrow and a word, so the direction never rests on colour alone. */
export function Delta({ value, riseIsGood = true, suffix }: Props) {
  const word = value >= 0 ? 'up' : 'down';
  return (
    <Typography.Text type={tone(value, riseIsGood)} className="text-xs tabular-nums" aria-label={`${word} ${formatAmount(Math.abs(value))}${suffix ? ` ${suffix}` : ''}`}>
      <Arrow value={value} /> {formatAmount(Math.abs(value))}{suffix ? <Typography.Text type="secondary" className="text-xs"> {suffix}</Typography.Text> : null}
    </Typography.Text>
  );
}
