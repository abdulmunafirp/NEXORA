import { Checkbox, Form, InputNumber, Select, Table, Typography } from 'antd';
import { formatMoney, formatWeight, isStockKind } from '../../models/purchasingModels';
import type { ReturnableBill, ReturnableLine, ReturnPreview } from '../../models/returnModels';

type Column = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, l: ReturnableLine) => React.ReactNode };

const field = (l: ReturnableLine, name: string) => ['lines', l.billLineId, name];

/** Return gross (a lot return) — disabled for value lines and when tag numbers are entered. */
function GrossCell({ line }: { readonly line: ReturnableLine }) {
  const tags = Form.useWatch<readonly string[] | undefined>(field(line, 'tagNumbers'));
  if (!isStockKind(line.lineKind)) return <Typography.Text type="secondary">value only</Typography.Text>;
  return (
    <Form.Item name={field(line, 'grossWeight')} noStyle>
      <InputNumber min={0.001} step={0.001} precision={3} placeholder={(tags ?? []).length > 0 ? 'from tags' : 'rest'} disabled={(tags ?? []).length > 0}
        addonAfter="g" className="w-full" />
    </Form.Item>
  );
}

/** Tag numbers of pieces tagged from the bill's lot (jewellery only). */
function TagsCell({ line }: { readonly line: ReturnableLine }) {
  if (line.lineKind !== 'Jewellery') return null;
  return (
    <Form.Item name={field(line, 'tagNumbers')} noStyle>
      <Select mode="tags" tokenSeparators={[',', ' ']} open={false} placeholder="tag numbers" className="w-full" />
    </Form.Item>
  );
}

/** What the line can still return and the lot's open weight in the bill's branch. */
function RemainingCell({ line, stockKnown }: { readonly line: ReturnableLine; readonly stockKnown: boolean }) {
  const lot = line.lotNumber ? `${line.lotNumber}: ${stockKnown ? formatWeight(line.lotOpenWeight) : 'stock not available'}` : null;
  return (
    <span className="tabular-nums">
      {isStockKind(line.lineKind) && <span className="block">{formatWeight(line.remainingGrossWeight)}</span>}
      <span className="block">{formatMoney(line.remainingAmount)}</span>
      {lot && <span className="block text-ink-muted">Lot {lot}</span>}
    </span>
  );
}

function columns(bill: ReturnableBill, preview: ReturnPreview | null): Column[] {
  const computed = (l: ReturnableLine) => preview?.lines.find((p) => p.billLineId === l.billLineId);
  return [
    { key: 'selected', title: 'Return', width: 70, render: (_, l) => <Form.Item name={field(l, 'selected')} valuePropName="checked" noStyle><Checkbox disabled={l.remainingAmount <= 0} /></Form.Item> },
    { key: 'item', title: 'Bill line', render: (_, l) => <span>{l.lineNo}. {l.description} <span className="text-ink-muted">{l.categoryCode} · {l.lineKind}</span></span> },
    { key: 'billed', title: 'Billed', width: 140, render: (_, l) => <span className="tabular-nums">{isStockKind(l.lineKind) && <span className="block">{formatWeight(l.grossWeight)}</span>}{formatMoney(l.amount)}</span> },
    { key: 'remaining', title: 'Can return', width: 190, render: (_, l) => <RemainingCell line={l} stockKnown={bill.stockAvailable} /> },
    { key: 'gross', title: 'Return gross', width: 150, render: (_, l) => <GrossCell line={l} /> },
    { key: 'tags', title: 'Tag numbers', width: 180, render: (_, l) => <TagsCell line={l} /> },
    { key: 'amount', title: 'Amount', width: 150, render: (_, l) => <Form.Item name={field(l, 'amount')} noStyle><InputNumber min={0.01} step={0.01} precision={2} placeholder="proportional" className="w-full" /></Form.Item> },
    { key: 'computed', title: 'Amount + GST', width: 150, render: (_, l) => { const c = computed(l); return c ? <span className="tabular-nums">{formatMoney(c.amount)} + {formatMoney(c.taxAmount)}</span> : '—'; } },
  ];
}

/** The bill's lines with what each can still return; tick *Return* and enter the weight (or tags) and, if agreed otherwise, the amount. */
export function ReturnLineGrid({ bill, preview }: { readonly bill: ReturnableBill; readonly preview: ReturnPreview | null }) {
  return <Table rowKey="billLineId" size="small" pagination={false} dataSource={[...bill.lines]} columns={columns(bill, preview)} scroll={{ x: 1100 }} />;
}
