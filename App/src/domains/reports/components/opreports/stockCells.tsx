import { Typography } from 'antd';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatWeight } from '@/domains/inventory/models/stockModels';

/** A weight in grams with 3 decimals (the shared weight formatter). */
export function Weight({ value }: { readonly value: number }) {
  return <span className="tabular-nums">{formatWeight(value)}</span>;
}

/** A stock value, or a muted dash when the user may not see cost (value null without inventory.cost.view). */
export function StockValue({ value }: { readonly value: number | null }) {
  if (value === null) return <Typography.Text type="secondary">—</Typography.Text>;
  return <span className="tabular-nums">{formatAmount(value)}</span>;
}

/** A signed quantity of a ledger leg: + into the selection, − out of it. */
export function Signed({ value, weight = true }: { readonly value: number; readonly weight?: boolean }) {
  const text = weight ? formatWeight(Math.abs(value)) : String(Math.abs(value));
  return <span className={`tabular-nums ${value < 0 ? 'text-red-600' : ''}`}>{value < 0 ? `−${text}` : text}</span>;
}
