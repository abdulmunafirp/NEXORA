import { Tag, Tooltip } from 'antd';
import {
  INVOICE_STATUS_COLORS, INVOICE_STATUS_LABELS, STOCK_COLORS, STOCK_LABELS, type SalesInvoiceStatus, type SalesStockStatus,
} from '../../models/invoiceModels';

/** An invoice status as a coloured tag. */
export function InvoiceStatusTag({ status }: { readonly status: SalesInvoiceStatus }) {
  return <Tag color={INVOICE_STATUS_COLORS[status]}>{INVOICE_STATUS_LABELS[status]}</Tag>;
}

/** The stock issue of a posted invoice (Inventory's SL/… document). */
export function StockTag({ status, document, message }: { readonly status: SalesStockStatus; readonly document: string | null; readonly message?: string | null }) {
  const tag = <Tag color={STOCK_COLORS[status]}>{document ?? STOCK_LABELS[status]}</Tag>;
  return message ? <Tooltip title={message}>{tag}</Tooltip> : tag;
}
