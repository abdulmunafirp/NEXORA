import { Tag, Tooltip } from 'antd';
import {
  OLD_GOLD_STATUS_COLORS, OLD_GOLD_STATUS_LABELS, OLD_GOLD_STOCK_COLORS, OLD_GOLD_STOCK_LABELS, SETTLEMENT_LABELS,
  type OldGoldSettlement, type OldGoldStatus, type OldGoldStockStatus,
} from '../../models/oldGoldModels';

/** A receipt status as a coloured tag. */
export function OldGoldStatusTag({ status }: { readonly status: OldGoldStatus }) {
  return <Tag color={OLD_GOLD_STATUS_COLORS[status]}>{OLD_GOLD_STATUS_LABELS[status]}</Tag>;
}

/** The old gold received into stock (Inventory's OGS/… document), with the refusal reason. */
export function OldGoldStockTag({ status, document, message }: { readonly status: OldGoldStockStatus; readonly document: string | null; readonly message?: string | null }) {
  const tag = <Tag color={OLD_GOLD_STOCK_COLORS[status]}>{document ?? OLD_GOLD_STOCK_LABELS[status]}</Tag>;
  return message ? <Tooltip title={message}>{tag}</Tooltip> : tag;
}

/** Paid out or kept as metal credit. */
export function SettlementTag({ settlement }: { readonly settlement: OldGoldSettlement }) {
  return <Tag color={settlement === 'PayOut' ? 'blue' : 'gold'}>{SETTLEMENT_LABELS[settlement]}</Tag>;
}

