import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, Descriptions, Table, Tag } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import type { MoneyDocument, MoneyKind } from '../../hooks/useMoneyActions';
import {
  MONEY_STATUS_COLORS, MONEY_STATUS_LABELS, OPEN_ITEM_KIND_LABELS, ReceiptPermissions, type CustomerMoneyStatus, type CustomerReceipt, type CustomerRefund,
} from '../../models/receiptModels';
import { MODE_LABELS, formatMoney } from '../../models/salesModels';
import { customerReceiptService, customerRefundService } from '../../services/receiptService';
import { AccountingTag } from '../OrderAdvances';
import { printReceipt, printRefund } from './moneyPrint';

/** A receipt or refund status as a coloured tag. */
export function MoneyStatusTag({ status }: { readonly status: CustomerMoneyStatus }) {
  return <Tag color={MONEY_STATUS_COLORS[status]}>{MONEY_STATUS_LABELS[status]}</Tag>;
}

const isReceipt = (d: MoneyDocument): d is CustomerReceipt => 'receiptDate' in d;
const dateOf = (d: MoneyDocument) => (isReceipt(d) ? d.receiptDate : d.refundDate);
const modeText = (d: MoneyDocument) => `${MODE_LABELS[d.mode]} · ${d.bankAccountName}${d.chequeNumber ? ` · cheque ${d.chequeNumber}${d.chequeDate ? ` of ${formatAccountingDate(d.chequeDate)}` : ''}` : ''}`;

/** Allocated, discount and on account of a receipt; the reason of a refund. */
function KindFacts({ value: d }: { readonly value: MoneyDocument }) {
  if (!isReceipt(d)) return <Descriptions.Item label="Reason" span={2}>{d.reason}</Descriptions.Item>;
  return (
    <Descriptions.Item label="Split" span={2}>
      Allocated {formatMoney(d.allocated)}{d.discount > 0 && ` · discount ${formatMoney(d.discount)}`} · on account {formatMoney(d.onAccount)}{d.notes && <span className="text-ink-muted"> · {d.notes}</span>}
    </Descriptions.Item>
  );
}

function MoneyFacts({ value: d }: { readonly value: MoneyDocument }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><MoneyStatusTag status={d.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(dateOf(d))}</Descriptions.Item>
      <Descriptions.Item label="Customer">{d.customerName} ({d.customerCode})</Descriptions.Item>
      <Descriptions.Item label="Branch">{d.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Amount"><b>{formatMoney(d.amount)}</b></Descriptions.Item>
      <Descriptions.Item label="Mode">{modeText(d)}{d.reference && <span className="text-ink-muted"> · {d.reference}</span>}</Descriptions.Item>
      <KindFacts value={d} />
      <Descriptions.Item label="Accounting"><AccountingTag status={d.accountingStatus} journal={d.journalNumber} message={d.accountingMessage} /></Descriptions.Item>
      {d.submittedAt && <Descriptions.Item label="Submitted">{formatDateTime(d.submittedAt)} · {userLabel(d.submittedBy)}</Descriptions.Item>}
      {d.postedAt && <Descriptions.Item label="Posted">{formatDateTime(d.postedAt)} · {userLabel(d.postedBy)}</Descriptions.Item>}
      {d.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(d.cancelledAt)} · {userLabel(d.cancelledBy)}</Descriptions.Item>}
    </Descriptions>
  );
}

type Row = { readonly id: string; readonly lineNo: number; readonly documentRef: string; readonly kind?: string; readonly openAmount: number; readonly amount: number; readonly discount?: number };

const allocationColumns = (receipt: boolean) => [
  { key: 'no', title: '#', width: 40, render: (_: unknown, a: Row) => a.lineNo },
  { key: 'ref', title: receipt ? 'Invoice' : 'Advance / credit', render: (_: unknown, a: Row) => <span><b>{a.documentRef}</b>{a.kind && <Tag className="ml-1">{OPEN_ITEM_KIND_LABELS[a.kind] ?? a.kind}</Tag>}</span> },
  { key: 'open', title: 'Outstanding then', width: 150, render: (_: unknown, a: Row) => formatMoney(a.openAmount) },
  ...(receipt ? [{ key: 'discount', title: 'Discount', width: 120, render: (_: unknown, a: Row) => formatMoney(a.discount ?? 0) }] : []),
  { key: 'amount', title: receipt ? 'Allocated' : 'Refunded', width: 150, render: (_: unknown, a: Row) => <b>{formatMoney(a.amount)}</b> },
];

/** Print receipt / Print refund voucher (sales.receipt.print) once posted. */
function PrintButton({ value: d, kind }: { readonly value: MoneyDocument; readonly kind: MoneyKind }) {
  const { run, busy } = useAction();
  const allowed = usePermissions().has(ReceiptPermissions.print);
  if (d.status !== 'Posted' || !allowed) return null;
  const print = () => void run(async () => (kind === 'receipt' ? printReceipt(await customerReceiptService.print(d.id)) : printRefund(await customerRefundService.print(d.id))));
  return <Button icon={<PrinterOutlined />} onClick={print} loading={busy} className="self-start">{kind === 'receipt' ? 'Print receipt' : 'Print refund voucher'}</Button>;
}

/** A submitted, posted, rejected or cancelled receipt / refund (or a draft the user may not change). */
export function MoneyView({ value: d, kind }: { readonly value: CustomerReceipt | CustomerRefund; readonly kind: MoneyKind }) {
  const rows: readonly Row[] = d.allocations;
  return (
    <div className="flex flex-col gap-4">
      {d.status === 'Submitted' && <Alert type="info" showIcon message="Being posted" description="Waiting for the approval workflow; it is numbered and posted once approved." />}
      {d.rejectionReason && <Alert type="error" showIcon message="Rejected" description={d.rejectionReason} />}
      <MoneyFacts value={d} />
      <PrintButton value={d} kind={kind} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...rows]} columns={allocationColumns(kind === 'receipt')}
        locale={{ emptyText: kind === 'receipt' ? 'Not allocated: the whole receipt is on account.' : 'No items.' }} />
    </div>
  );
}
