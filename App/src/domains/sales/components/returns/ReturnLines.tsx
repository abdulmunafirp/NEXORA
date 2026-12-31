import { Alert, Form, Table, Tag } from 'antd';
import type { Key } from 'react';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ReturnableInvoice, ReturnableLine } from '../../models/returnModels';
import { formatMoney, formatWeight } from '../../models/salesModels';

const COLUMNS = [
  { key: 'no', title: '#', width: 40, render: (_: unknown, l: ReturnableLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: ReturnableLine) => (
    <span>{l.tagNo ? <Tag>{l.tagNo}</Tag> : <Tag color="blue">Service</Tag>}{l.description} <span className="text-ink-muted">{l.categoryCode}{l.purityCode ? ` · ${l.purityCode}` : ''}{l.huid ? ` · HUID ${l.huid}` : ''}</span></span>) },
  { key: 'weight', title: 'Net wt', width: 110, render: (_: unknown, l: ReturnableLine) => formatWeight(l.netWeight) },
  { key: 'taxable', title: 'Taxable', width: 130, render: (_: unknown, l: ReturnableLine) => formatMoney(l.taxable) },
  { key: 'gst', title: 'GST', width: 110, render: (_: unknown, l: ReturnableLine) => formatMoney(l.tax) },
  { key: 'value', title: 'Value', width: 130, render: (_: unknown, l: ReturnableLine) => <b>{formatMoney(l.lineValue)}</b> },
  { key: 'held', title: '', width: 200, render: (_: unknown, l: ReturnableLine) => (l.returnable ? null : <span className="text-ink-muted">{l.heldBy ?? 'Not returnable'}</span>) },
];

/** The return window of the invoice, or why nothing can be returned. */
function WindowNote({ invoice: i }: { readonly invoice: ReturnableInvoice }) {
  if (!i.windowOpen) return <Alert type="warning" showIcon message={`The return window closed on ${i.windowEnds ? formatAccountingDate(i.windowEnds) : ''}.`} />;
  if (i.stockStatus !== 'Issued') return <Alert type="warning" showIcon message="The pieces of this invoice are not issued by Inventory yet; return them once they are." />;
  return <div className="text-ink-muted">{i.windowEnds ? `Returns are taken until ${formatAccountingDate(i.windowEnds)}.` : 'No return window.'} The credit note uses the invoice&apos;s own figures.</div>;
}

interface LineTableProps {
  readonly invoice: ReturnableInvoice;
  readonly value?: readonly string[];
  readonly onChange?: (value: string[]) => void;
}

/** The form control of `lineIds`: a table with a tick per line (lines held by another return, or service lines, cannot be ticked). */
function LineTable({ invoice, value = [], onChange }: LineTableProps) {
  const select = (keys: Key[]) => onChange?.(keys.map(String));
  return (
    <Table rowKey="invoiceLineId" size="small" pagination={false} dataSource={[...invoice.lines]} columns={COLUMNS} scroll={{ x: 900 }}
      rowSelection={{ selectedRowKeys: [...value], onChange: select, getCheckboxProps: (l) => ({ disabled: !l.returnable && !value.includes(l.invoiceLineId) }) }} />
  );
}

const required = (_: unknown, v: readonly string[] | undefined) => ((v?.length ?? 0) > 0 ? Promise.resolve() : Promise.reject(new Error('Tick the pieces returned.')));

/** The invoice's lines and its return window: tick the pieces taken back. */
export function ReturnLines({ invoice }: { readonly invoice: ReturnableInvoice }) {
  return (
    <div className="flex flex-col gap-2">
      <WindowNote invoice={invoice} />
      <Form.Item name="lineIds" rules={[{ validator: required }]} className="mb-0">
        <LineTable invoice={invoice} />
      </Form.Item>
    </div>
  );
}
