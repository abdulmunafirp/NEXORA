import { Tag } from 'antd';
import { formatAmount } from '@/domains/accounts/models/amountFormat';

/** An amount with Indian grouping (negative with a minus: returns and credit notes). */
export function Money({ value }: { readonly value: number }) {
  return <span className="tabular-nums">{formatAmount(value)}</span>;
}

/** Customer name with the walk-in / B2B markers. */
export function PartyName({ name, walkIn, b2b }: { readonly name: string; readonly walkIn: boolean; readonly b2b: boolean }) {
  return (
    <>
      {name}
      {walkIn && <Tag className="ml-1">Walk-in</Tag>}
      {b2b && <Tag color="blue" className="ml-1">B2B</Tag>}
    </>
  );
}

/** Intra / inter-state and B2B / B2C of a GST row. */
export function SupplyTags({ b2b, interState }: { readonly b2b: boolean; readonly interState: boolean }) {
  return (
    <>
      <Tag color={b2b ? 'blue' : 'default'}>{b2b ? 'B2B' : 'B2C'}</Tag>
      <Tag color={interState ? 'purple' : 'default'}>{interState ? 'Inter-state' : 'Intra-state'}</Tag>
    </>
  );
}
