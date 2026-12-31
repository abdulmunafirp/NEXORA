import { Tag, Tooltip } from 'antd';
import {
  RETURN_STATUS_COLORS, RETURN_STATUS_LABELS, RETURN_STOCK_COLORS, RETURN_STOCK_LABELS, type SalesReturnStatus, type SalesReturnStockStatus,
} from '../../models/returnModels';

/** A return status as a coloured tag. */
export function ReturnStatusTag({ status }: { readonly status: SalesReturnStatus }) {
  return <Tag color={RETURN_STATUS_COLORS[status]}>{RETURN_STATUS_LABELS[status]}</Tag>;
}

/** The pieces taken back into stock (Inventory's SRN/… document), with the refusal reason. */
export function ReturnStockTag({ status, document, message }: { readonly status: SalesReturnStockStatus; readonly document: string | null; readonly message?: string | null }) {
  const tag = <Tag color={RETURN_STOCK_COLORS[status]}>{document ?? RETURN_STOCK_LABELS[status]}</Tag>;
  return message ? <Tooltip title={message}>{tag}</Tooltip> : tag;
}
