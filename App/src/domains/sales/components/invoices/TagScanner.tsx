import { BarcodeOutlined } from '@ant-design/icons';
import { Form, Input } from 'antd';
import type { FormInstance } from 'antd';
import { useState } from 'react';
import { describeError } from '@/shared/errors/errorDetails';
import { formatWeight, type SalesOrder } from '../../models/salesModels';
import type { SalesInvoicePiece } from '../../models/invoiceModels';
import { salesInvoiceService } from '../../services/invoiceService';
import type { InvoiceForm, InvoiceItemForm } from './invoiceForm';

/** Why a scanned piece cannot go on the invoice (the server checks the same rules again on save and posting). */
function refusal(piece: SalesInvoicePiece, lines: readonly InvoiceItemForm[]): string | null {
  if (lines.some((l) => l.tagNo?.toUpperCase() === piece.tagNo.toUpperCase())) return `${piece.tagNo} is already on this invoice.`;
  if (!piece.available) return `${piece.tagNo} cannot be sold: it is ${piece.status === 'InStock' ? 'held by another document' : piece.status}.`;
  if (piece.huidRequired && !piece.huid) return `${piece.tagNo} has no HUID; its category needs one before it can be sold.`;
  return null;
}

/**
 * C9b: the open line of a custom order a made piece sells – the first not yet invoiced nor on the invoice, of the piece's category and karat
 * (null = sold as a plain piece).
 */
function orderLineOf(order: SalesOrder | null, piece: SalesInvoicePiece, lines: readonly InvoiceItemForm[]): string | null {
  if (order?.orderType !== 'Custom') return null;
  const used = new Set(lines.map((l) => l.orderLineId).filter(Boolean));
  return order.lines.find((l) => !l.invoicedInvoiceId && !used.has(l.id) && l.categoryId === piece.categoryId && l.purityId === piece.purityId)?.id ?? null;
}

const addedText = (piece: SalesInvoicePiece, orderLine: boolean) =>
  `Added ${piece.tagNo}: ${piece.description ?? piece.categoryCode ?? ''} ${piece.purityCode ?? ''} · ${formatWeight(piece.netWeight)} net${orderLine ? ' (order line)' : ''}`;

interface ScannerProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly invoiceId: string | null;
  readonly order: SalesOrder | null;
}

/** Tag input of the counter: type or scan a tag (scanners end with Enter) and the piece is added as an item (on an order's line when it matches). */
export function TagScanner({ form, invoiceId, order }: ScannerProps) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const [tag, setTag] = useState('');
  const [message, setMessage] = useState<{ readonly error: boolean; readonly text: string } | null>(null);
  const [loading, setLoading] = useState(false);
  const add = async (value: string) => {
    const tagNo = value.trim();
    if (!tagNo || !unitId) { setMessage({ error: true, text: unitId ? 'Enter a tag.' : 'Choose the branch first.' }); return; }
    setLoading(true);
    try {
      const piece = await salesInvoiceService.piece(unitId, tagNo, invoiceId);
      const lines = (form.getFieldValue('lines') as InvoiceItemForm[] | undefined) ?? [];
      const why = refusal(piece, lines);
      if (why) { setMessage({ error: true, text: why }); return; }
      const orderLineId = orderLineOf(order, piece, lines);
      form.setFieldValue('lines', [...lines, { tagNo: piece.tagNo, description: piece.description, orderLineId }]);
      setMessage({ error: false, text: addedText(piece, orderLineId !== null) });
      setTag('');
    } catch (error) {
      setMessage({ error: true, text: describeError(error) });
    } finally { setLoading(false); }
  };
  return (
    <div className="flex flex-col gap-1">
      <Input.Search value={tag} onChange={(e) => setTag(e.target.value)} onSearch={(v) => void add(v)} loading={loading} enterButton="Add item"
        prefix={<BarcodeOutlined />} placeholder="Scan or type the tag number" maxLength={40} autoComplete="off" aria-label="Tag number" />
      {message && <span className={message.error ? 'text-red-600' : 'text-ink-muted'}>{message.text}</span>}
    </div>
  );
}
