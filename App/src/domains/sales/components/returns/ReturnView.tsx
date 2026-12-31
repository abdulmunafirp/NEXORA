import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, Descriptions, Popconfirm, Space, Table, Tag } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { RETURN_TENDER_LABELS, ReturnPermissions, type SalesReturn, type SalesReturnLine, type SalesReturnTender } from '../../models/returnModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import { salesReturnService } from '../../services/returnService';
import { AccountingTag } from '../OrderAdvances';
import { ReturnFigures } from './ReturnFigures';
import { ReturnStatusTag, ReturnStockTag } from './ReturnParts';
import { printCreditNote } from './returnPrint';

type Saved = (r: SalesReturn) => void;

const customerText = (r: SalesReturn) => (r.isWalkIn
  ? `${r.walkInName ?? ''}${r.walkInMobile ? ` · ${r.walkInMobile}` : ''} (walk-in, ${r.customerCode})`
  : `${r.customerName} (${r.customerCode})${r.customerGstin ? ` · GSTIN ${r.customerGstin}` : ''}`);

function ReturnFacts({ value: r }: { readonly value: SalesReturn }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><ReturnStatusTag status={r.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(r.returnDate)}</Descriptions.Item>
      <Descriptions.Item label="Invoice">{r.invoiceNumber} of {formatAccountingDate(r.invoiceDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{r.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Customer" span={2}>{customerText(r)}</Descriptions.Item>
      <Descriptions.Item label="Reason" span={2}>{r.reason}</Descriptions.Item>
      <Descriptions.Item label="Settled">Refunded {formatMoney(r.refunded)} · credit {formatMoney(r.credit)}{r.invoiceOpen > 0 && <span className="text-ink-muted"> · {formatMoney(r.invoiceOpen)} was owed on the invoice</span>}</Descriptions.Item>
      <Descriptions.Item label="Stock"><ReturnStockTag status={r.stockStatus} document={r.stockDocumentNumber} message={r.stockMessage} /></Descriptions.Item>
      <Descriptions.Item label="Accounting"><AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={r.accountingMessage} /></Descriptions.Item>
      {r.submittedAt && <Descriptions.Item label="Submitted">{formatDateTime(r.submittedAt)} · {userLabel(r.submittedBy)}</Descriptions.Item>}
      {r.postedAt && <Descriptions.Item label="Posted">{formatDateTime(r.postedAt)} · {userLabel(r.postedBy)}</Descriptions.Item>}
      {r.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(r.cancelledAt)} · {userLabel(r.cancelledBy)}</Descriptions.Item>}
    </Descriptions>
  );
}

const lineColumns = (showCost: boolean) => [
  { key: 'no', title: '#', width: 40, render: (_: unknown, l: SalesReturnLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: SalesReturnLine) => (
    <span><Tag>{l.tagNo}</Tag>{l.description} <span className="text-ink-muted">{l.categoryCode}{l.purityCode ? ` · ${l.purityCode}` : ''}{l.huid ? ` · HUID ${l.huid}` : ''} · invoice line {l.invoiceLineNo}</span></span>) },
  { key: 'weight', title: 'Net / fine', width: 170, render: (_: unknown, l: SalesReturnLine) => `${formatWeight(l.netWeight)} / ${formatWeight(l.fineWeight)}` },
  { key: 'taxable', title: 'Taxable', width: 130, render: (_: unknown, l: SalesReturnLine) => formatMoney(l.taxable) },
  { key: 'gst', title: 'GST', width: 110, render: (_: unknown, l: SalesReturnLine) => formatMoney(l.tax) },
  ...(showCost ? [{ key: 'cost', title: 'Cost', width: 120, render: (_: unknown, l: SalesReturnLine) => (l.cost === null ? '—' : formatMoney(l.cost)) }] : []),
];

const TENDER_COLUMNS = [
  { key: 'mode', title: 'Settled by', render: (_: unknown, t: SalesReturnTender) => <span>{RETURN_TENDER_LABELS[t.mode]}{t.bankAccountName && ` · ${t.bankAccountName}`}{t.reference && <span className="text-ink-muted"> · {t.reference}</span>}</span> },
  { key: 'amount', title: 'Amount', width: 150, render: (_: unknown, t: SalesReturnTender) => formatMoney(t.amount) },
];

/** Retry stock (sales.return.post) after Inventory refused to take the pieces back, and Print credit note (sales.return.print) once posted. */
function ReturnActions({ value: r, onSaved }: { readonly value: SalesReturn; readonly onSaved: Saved }) {
  const { has } = usePermissions();
  const { run, busy } = useAction();
  const retry = async () => { const saved = await run(() => salesReturnService.retryStock(r), { success: 'Stock return requested again.' }); if (saved) onSaved(saved); };
  const print = () => void run(async () => printCreditNote(await salesReturnService.print(r.id)));
  if (r.status !== 'Posted') return null;
  return (
    <Space wrap>
      {has(ReturnPermissions.post) && r.stockStatus === 'Failed' && (
        <Popconfirm title="Ask Inventory to take the pieces back again?" onConfirm={() => void retry()}><Button loading={busy}>Retry stock</Button></Popconfirm>)}
      {has(ReturnPermissions.print) && <Button icon={<PrinterOutlined />} onClick={print} loading={busy}>Print credit note</Button>}
    </Space>
  );
}

/** A submitted, posted, rejected or cancelled return (or a draft the user may not change). */
export function ReturnView({ value: r, onSaved }: { readonly value: SalesReturn; readonly onSaved: Saved }) {
  const showCost = r.lines.some((l) => l.cost !== null);
  return (
    <div className="flex flex-col gap-4">
      {r.status === 'Submitted' && <Alert type="info" showIcon message="Being posted" description="Waiting for the approval workflow; the credit note is numbered and posted once approved." />}
      {r.rejectionReason && <Alert type="error" showIcon message="Rejected" description={r.rejectionReason} />}
      {r.stockStatus === 'Failed' && <Alert type="warning" showIcon message="Inventory did not take the pieces back" description={r.stockMessage} />}
      <ReturnFacts value={r} />
      <ReturnActions value={r} onSaved={onSaved} />
      <ReturnFigures value={r} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...r.lines]} columns={lineColumns(showCost)} scroll={{ x: 900 }} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...r.tenders]} columns={TENDER_COLUMNS} />
    </div>
  );
}
