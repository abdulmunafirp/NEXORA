import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, Descriptions, Popconfirm, Space, Table, Tag } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { InvoicePermissions, TENDER_LABELS, type SalesInvoice, type SalesInvoiceLine, type SalesInvoiceTender } from '../../models/invoiceModels';
import { formatMaking, formatMoney, formatWeight } from '../../models/salesModels';
import { salesInvoiceService } from '../../services/invoiceService';
import { AccountingTag } from '../OrderAdvances';
import { approvalText } from './invoiceForm';
import { InvoiceStatusTag, StockTag } from './InvoiceParts';
import { InvoiceReturns } from './InvoiceReturns';
import { printInvoice } from './invoicePrint';

type Saved = (i: SalesInvoice) => void;

const customerText = (i: SalesInvoice) => (i.isWalkIn
  ? `${i.walkInName ?? ''}${i.walkInMobile ? ` · ${i.walkInMobile}` : ''} (walk-in, ${i.customerCode})`
  : `${i.customerName} (${i.customerCode})${i.customerGstin ? ` · GSTIN ${i.customerGstin}` : ''}`);

function InvoiceFacts({ value: i }: { readonly value: SalesInvoice }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><InvoiceStatusTag status={i.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(i.invoiceDate)}</Descriptions.Item>
      <Descriptions.Item label="Customer" span={2}>{customerText(i)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{i.unitName ?? '—'}</Descriptions.Item>
      {i.orderNumber && <Descriptions.Item label="Order">{i.orderNumber}</Descriptions.Item>}
      {i.dueDate && <Descriptions.Item label="Credit due">{formatAccountingDate(i.dueDate)}</Descriptions.Item>}
      <Descriptions.Item label="Total"><b>{formatMoney(i.total)}</b> <span className="text-ink-muted">(taxable {formatMoney(i.taxable)}, GST {formatMoney(i.tax)}{i.interState ? ', IGST' : ''})</span></Descriptions.Item>
      <Descriptions.Item label="Stock"><StockTag status={i.stockStatus} document={i.stockDocumentNumber} message={i.stockMessage} /></Descriptions.Item>
      <Descriptions.Item label="Accounting"><AccountingTag status={i.accountingStatus} journal={i.journalNumber} message={i.accountingMessage} /></Descriptions.Item>
      {i.submittedAt && <Descriptions.Item label="Sent for approval">{formatDateTime(i.submittedAt)} · {userLabel(i.submittedBy)}</Descriptions.Item>}
      {i.postedAt && <Descriptions.Item label="Posted">{formatDateTime(i.postedAt)} · {userLabel(i.postedBy)}</Descriptions.Item>}
      {i.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(i.cancelledAt)} · {userLabel(i.cancelledBy)}</Descriptions.Item>}
    </Descriptions>
  );
}

const lineColumns = (showCost: boolean) => [
  { key: 'no', title: '#', width: 40, render: (_: unknown, l: SalesInvoiceLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: SalesInvoiceLine) => (
    <span>{l.tagNo ? <Tag>{l.tagNo}</Tag> : <Tag color="blue">Repair</Tag>}{l.description} <span className="text-ink-muted">{l.categoryCode}{l.purityCode ? ` · ${l.purityCode}` : ''}{l.huid ? ` · HUID ${l.huid}` : ''}</span></span>) },
  { key: 'weight', title: 'Net / fine', width: 170, render: (_: unknown, l: SalesInvoiceLine) => `${formatWeight(l.netWeight)} / ${formatWeight(l.fineWeight)}` },
  { key: 'rate', title: 'Rate', width: 190, render: (_: unknown, l: SalesInvoiceLine) => <RateText line={l} /> },
  { key: 'making', title: 'Making · wastage', width: 170, render: (_: unknown, l: SalesInvoiceLine) => `${formatMaking(l.makingBasis, l.makingValue)} · ${l.wastagePercent}%` },
  { key: 'discount', title: 'Discount', width: 110, render: (_: unknown, l: SalesInvoiceLine) => formatMoney(l.discount) },
  { key: 'gst', title: 'GST', width: 110, render: (_: unknown, l: SalesInvoiceLine) => `${formatMoney(l.tax)} (${l.taxRatePercent}%)` },
  { key: 'value', title: 'Value', width: 130, render: (_: unknown, l: SalesInvoiceLine) => <b>{formatMoney(l.lineValue)}</b> },
  ...(showCost ? [{ key: 'cost', title: 'Cost', width: 120, render: (_: unknown, l: SalesInvoiceLine) => formatMoney(l.cost) }] : []),
];

/** The rate of a line: board / changed, C9b locked (with the weight at the lock), or the service charge of a repair. */
function RateText({ line: l }: { readonly line: SalesInvoiceLine }) {
  if (l.kind === 'Service') return <span>Service</span>;
  if (l.rateSource === 'Locked' && l.lockedRate !== null) {
    return <span>{formatMoney(l.lockedRate)}/g on {formatWeight(l.lockedWeight)}{l.netWeight > l.lockedWeight && l.rate !== null ? `, ${formatMoney(l.rate)}/g on the rest` : ''}<Tag color="gold" className="ml-1">Locked</Tag></span>;
  }
  return <span>{l.rate === null ? '—' : `${formatMoney(l.rate)}/g`}{l.rateSource === 'Override' && <Tag color="orange" className="ml-1">Changed</Tag>}</span>;
}

/** C14b: the old gold applied – fine weight and metal; the carried value released only with inventory.cost.view. */
const oldGoldTarget = (t: SalesInvoiceTender) =>
  `${formatWeight(t.oldGoldFine ?? 0)} fine ${t.oldGoldMetalCode ?? ''}${(t.oldGoldCarried ?? null) !== null ? ` · carried value released ${formatMoney(t.oldGoldCarried)}` : ''}`;

/** Account of a money tender, the AR advance adjusted, the due date of credit, or the old gold applied. */
const tenderTarget = (t: SalesInvoiceTender) => {
  if (t.mode === 'OldGold') return oldGoldTarget(t);
  if (t.mode === 'Advance') return t.advanceNumber ?? '—';
  if (t.mode === 'Credit') return t.dueDate ? `due ${formatAccountingDate(t.dueDate)}` : '—';
  return t.bankAccountName ?? '—';
};

const TENDER_COLUMNS = [
  { key: 'mode', title: 'Mode · account', render: (_: unknown, t: SalesInvoiceTender) => <span>{TENDER_LABELS[t.mode]} · {tenderTarget(t)}{t.reference && <span className="text-ink-muted"> · {t.reference}</span>}</span> },
  { key: 'amount', title: 'Amount', width: 150, render: (_: unknown, t: SalesInvoiceTender) => formatMoney(t.amount) },
];

/** Retry stock (sales.invoice.post) after Inventory refused the issue, and Print (sales.invoice.print) once posted. */
function InvoiceActions({ value: i, onSaved }: { readonly value: SalesInvoice; readonly onSaved: Saved }) {
  const permissions = usePermissions();
  const { run, busy } = useAction();
  const retry = async () => { const saved = await run(() => salesInvoiceService.retryStock(i), { success: 'Stock issue requested again.' }); if (saved) onSaved(saved); };
  const print = () => void run(async () => printInvoice(await salesInvoiceService.print(i.id)));
  if (i.status !== 'Posted') return null;
  return (
    <Space wrap>
      {permissions.has(InvoicePermissions.post) && i.stockStatus === 'Failed' && (
        <Popconfirm title="Ask Inventory to issue the stock again?" onConfirm={() => void retry()}><Button loading={busy}>Retry stock</Button></Popconfirm>)}
      {permissions.has(InvoicePermissions.print) && <Button icon={<PrinterOutlined />} onClick={print} loading={busy}>Print tax invoice</Button>}
    </Space>
  );
}

/** A posted, pending or cancelled invoice (or one the user may not change): facts, approval, actions, items and payment. */
export function InvoiceView({ value: i, onSaved }: { readonly value: SalesInvoice; readonly onSaved: Saved }) {
  const showCost = i.lines.some((l) => l.cost !== null);
  return (
    <div className="flex flex-col gap-4">
      {i.status === 'PendingApproval' && <Alert type="warning" showIcon message="Waiting for approval" description={approvalText(i.approvalReasons)} />}
      {i.rejectionReason && i.status !== 'Posted' && <Alert type="warning" showIcon message="Returned to draft" description={i.rejectionReason} />}
      {i.creditWarning && <Alert type="warning" showIcon message="Posted over the credit limit" description={i.creditWarning} />}
      <InvoiceFacts value={i} />
      <InvoiceActions value={i} onSaved={onSaved} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...i.lines]} columns={lineColumns(showCost)} scroll={{ x: 1100 }} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...i.tenders]} columns={TENDER_COLUMNS} locale={{ emptyText: 'No payment entered.' }} />
      <InvoiceReturns value={i} onSaved={onSaved} />
    </div>
  );
}
