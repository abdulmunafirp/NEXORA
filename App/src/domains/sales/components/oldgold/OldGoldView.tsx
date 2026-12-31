import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, Descriptions, Popconfirm, Space, Table, Tag } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import {
  OldGoldPermissions, oldGoldCustomer, type OldGoldLine, type OldGoldReceipt,
} from '../../models/oldGoldModels';
import { MODE_LABELS, formatMoney, formatWeight } from '../../models/salesModels';
import { oldGoldService } from '../../services/oldGoldService';
import { AccountingTag } from '../OrderAdvances';
import { LEDGER_COLUMNS } from './oldGoldColumns';
import { OldGoldStatusTag, OldGoldStockTag, SettlementTag } from './OldGoldParts';
import { printOldGoldVoucher } from './oldGoldPrint';

type Saved = (r: OldGoldReceipt) => void;

const paymentText = (r: OldGoldReceipt) => (r.settlement === 'PayOut'
  ? `${r.paymentMode ? MODE_LABELS[r.paymentMode] : ''}${r.bankAccountName ? ` · ${r.bankAccountName}` : ''}${r.paymentReference ? ` · ${r.paymentReference}` : ''}`
  : `Metal credit${r.orderNumber ? ` for order ${r.orderNumber}` : ''}`);

function OldGoldFacts({ value: r }: { readonly value: OldGoldReceipt }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><OldGoldStatusTag status={r.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(r.receiptDate)}</Descriptions.Item>
      <Descriptions.Item label="Seller">{oldGoldCustomer(r)}{r.isWalkIn ? ' (walk-in)' : ''}</Descriptions.Item>
      <Descriptions.Item label="Branch">{r.unitName ?? '—'} · {r.locationName}</Descriptions.Item>
      <Descriptions.Item label="Settlement"><SettlementTag settlement={r.settlement} />{paymentText(r)}</Descriptions.Item>
      <Descriptions.Item label="Value"><b>{formatMoney(r.totalValue)}</b> · fine {formatWeight(r.fineWeight)} g · credited {formatWeight(r.creditedFineWeight)} g {r.metalCode}</Descriptions.Item>
      <Descriptions.Item label="Stock"><OldGoldStockTag status={r.stockStatus} document={r.stockDocumentNumber} message={r.stockMessage} /></Descriptions.Item>
      <Descriptions.Item label="Accounting"><AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={r.accountingMessage} /></Descriptions.Item>
      {r.note && <Descriptions.Item label="Note" span={2}>{r.note}</Descriptions.Item>}
      {r.submittedAt && <Descriptions.Item label="Submitted">{formatDateTime(r.submittedAt)} · {userLabel(r.submittedBy)}</Descriptions.Item>}
      {r.postedAt && <Descriptions.Item label="Posted">{formatDateTime(r.postedAt)} · {userLabel(r.postedBy)}</Descriptions.Item>}
      {r.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(r.cancelledAt)} · {userLabel(r.cancelledBy)}</Descriptions.Item>}
    </Descriptions>
  );
}

const LINE_COLUMNS = [
  { key: 'no', title: '#', width: 40, render: (_: unknown, l: OldGoldLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: OldGoldLine) => <span>{l.description ?? l.categoryCode} <span className="text-ink-muted">{l.categoryCode} · {l.purityCode} · {l.pieces} pc</span></span> },
  { key: 'weight', title: 'Gross / net', width: 160, render: (_: unknown, l: OldGoldLine) => `${formatWeight(l.grossWeight)} / ${formatWeight(l.netWeight)}` },
  { key: 'fine', title: 'Fine (tested %)', width: 150, render: (_: unknown, l: OldGoldLine) => `${formatWeight(l.fineWeight)} (${l.testedPurityPercent}%)` },
  { key: 'credited', title: 'Credited (less %)', width: 160, render: (_: unknown, l: OldGoldLine) => `${formatWeight(l.creditedFineWeight)} (${l.deductionPercent}%)` },
  { key: 'value', title: 'Value', width: 130, render: (_: unknown, l: OldGoldLine) => formatMoney(l.value) },
  { key: 'lot', title: 'Lot', width: 140, render: (_: unknown, l: OldGoldLine) => (l.lotNumber ? <Tag>{l.lotNumber}</Tag> : '—') },
];

/** Retry stock (sales.oldgold.create) after Inventory refused the receipt, and Print voucher (sales.oldgold.print) once posted. */
function OldGoldActions({ value: r, onSaved }: { readonly value: OldGoldReceipt; readonly onSaved: Saved }) {
  const { has } = usePermissions();
  const { run, busy } = useAction();
  const retry = async () => { const saved = await run(() => oldGoldService.retryStock(r), { success: 'Stock receipt requested again.' }); if (saved) onSaved(saved); };
  const print = () => void run(async () => printOldGoldVoucher(await oldGoldService.print(r.id)));
  if (r.status !== 'Posted') return null;
  return (
    <Space wrap>
      {has(OldGoldPermissions.create) && r.stockStatus === 'Failed' && (
        <Popconfirm title="Ask Inventory to receive the old gold again?" onConfirm={() => void retry()}><Button loading={busy}>Retry stock</Button></Popconfirm>)}
      {has(OldGoldPermissions.print) && <Button icon={<PrinterOutlined />} onClick={print} loading={busy}>Print voucher</Button>}
    </Space>
  );
}

/** A submitted, posted or cancelled receipt (or a draft the user may not change). */
export function OldGoldView({ value: r, onSaved }: { readonly value: OldGoldReceipt; readonly onSaved: Saved }) {
  return (
    <div className="flex flex-col gap-4">
      {r.status === 'Submitted' && <Alert type="info" showIcon message="Being posted" description="Waiting for the approval workflow; the receipt is numbered and posted once approved." />}
      {r.rejectionReason && <Alert type="error" showIcon message="Returned to draft" description={r.rejectionReason} />}
      {r.stockStatus === 'Failed' && <Alert type="warning" showIcon message="Inventory did not receive the old gold" description={r.stockMessage} />}
      <OldGoldFacts value={r} />
      <OldGoldActions value={r} onSaved={onSaved} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...r.lines]} columns={LINE_COLUMNS} scroll={{ x: 900 }} />
      {r.ledger.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...r.ledger]} columns={LEDGER_COLUMNS} title={() => 'Customer metal ledger'} />}
    </div>
  );
}
