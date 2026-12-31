import { Tag, Tooltip } from 'antd';
import {
  RETURN_MODE_LABELS, RETURN_STOCK_COLORS, RETURN_STOCK_LABELS, type OldGoldReturnMode, type OldGoldReturnStockStatus,
} from '../../../models/oldGoldReturnModels';
import { formatMoney } from '../../../models/salesModels';

/** Cash, bank or in gold. */
export function ReturnModeTag({ mode }: { readonly mode: OldGoldReturnMode }) {
  return <Tag color={mode === 'Gold' ? 'gold' : 'blue'}>{RETURN_MODE_LABELS[mode]}</Tag>;
}

/** The gold given out of stock (Inventory's CMI/… document), with the refusal reason. */
export function ReturnStockTag({ status, document, message }: { readonly status: OldGoldReturnStockStatus; readonly document: string | null; readonly message?: string | null }) {
  const tag = <Tag color={RETURN_STOCK_COLORS[status]}>{document ?? RETURN_STOCK_LABELS[status]}</Tag>;
  return message ? <Tooltip title={message}>{tag}</Tooltip> : tag;
}

/** A gain (+) or loss (−) as the server gives it; nothing without inventory.cost.view. */
export function GainLoss({ value }: { readonly value: number | null }) {
  if (value === null) return <span>—</span>;
  return <span className={`tabular-nums ${value < 0 ? 'text-red-600' : 'text-green-700'}`}>{value < 0 ? `Loss ${formatMoney(-value)}` : `Gain ${formatMoney(value)}`}</span>;
}
