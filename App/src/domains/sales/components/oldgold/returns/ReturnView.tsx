import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, Descriptions, Popconfirm, Space, Table, Tag } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { OldGoldPermissions } from '../../../models/oldGoldModels';
import type { OldGoldReturn, OldGoldReturnLine } from '../../../models/oldGoldReturnModels';
import { MODE_LABELS, formatMoney, formatWeight } from '../../../models/salesModels';
import { oldGoldReturnService } from '../../../services/oldGoldReturnService';
import { AccountingTag } from '../../OrderAdvances';
import { LEDGER_COLUMNS } from '../oldGoldColumns';
import { OldGoldStatusTag } from '../OldGoldParts';
import { printReturnVoucher } from './returnPrint';
import { GainLoss, ReturnModeTag, ReturnStockTag } from './ReturnParts';

type Saved = (r: OldGoldReturn) => void;

const paidText = (r: OldGoldReturn) => (r.mode === 'Gold'
  ? `${r.lines.length} lot(s) given back`
  : `${formatMoney(r.amount)} at ${formatMoney(r.fineRate)}/g fine · ${r.paymentMode ? MODE_LABELS[r.paymentMode] : ''}${r.bankAccountName ? ` · ${r.bankAccountName}` : ''}${r.paymentReference ? ` · ${r.paymentReference}` : ''}`);

function ReturnFacts({ value: r }: { readonly value: OldGoldReturn }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><OldGoldStatusTag status={r.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(r.returnDate)}</Descriptions.Item>
      <Descriptions.Item label="Customer">{r.customerName} ({r.customerCode})</Descriptions.Item>
      <Descriptions.Item label="Branch">{r.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Returned"><b>{formatWeight(r.fineWeight)} g</b> fine {r.metalCode}</Descriptions.Item>
      <Descriptions.Item label="As"><ReturnModeTag mode={r.mode} />{paidText(r)}</Descriptions.Item>
      {r.carriedReleased !== null && <Descriptions.Item label="Carried value released">{formatMoney(r.carriedReleased)}</Descriptions.Item>}
      {r.cost !== null && <Descriptions.Item label="Stock cost">{formatMoney(r.cost)}</Descriptions.Item>}
      {r.gainLoss !== null && <Descriptions.Item label="Gain / loss"><GainLoss value={r.gainLoss} /></Descriptions.Item>}
      {r.mode === 'Gold' && <Descriptions.Item label="Stock"><ReturnStockTag status={r.stockStatus} document={r.stockDocumentNumber} message={r.stockMessage} /></Descriptions.Item>}
      <Descriptions.Item label="Accounting"><AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={r.accountingMessage} /></Descriptions.Item>
      {r.note && <Descriptions.Item label="Note" span={2}>{r.note}</Descriptions.Item>}
      {r.postedAt && <Descriptions.Item label="Posted">{formatDateTime(r.postedAt)} · {userLabel(r.postedBy)}</Descriptions.Item>}
      {r.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(r.cancelledAt)} · {userLabel(r.cancelledBy)}</Descriptions.Item>}
    </Descriptions>
  );
}

const LINE_COLUMNS = [
  { key: 'no', title: '#', width: 40, render: (_: unknown, l: OldGoldReturnLine) => l.lineNo },
  { key: 'lot', title: 'Lot', render: (_: unknown, l: OldGoldReturnLine) => <span><Tag>{l.lotNumber}</Tag><span className="text-ink-muted">{l.categoryCode} · {l.purityCode ?? ''} {l.purityPercent}%</span></span> },
  { key: 'gross', title: 'Weight (g)', width: 120, render: (_: unknown, l: OldGoldReturnLine) => formatWeight(l.grossWeight) },
  { key: 'fine', title: 'Fine (g)', width: 120, render: (_: unknown, l: OldGoldReturnLine) => formatWeight(l.fineWeight) },
  { key: 'cost', title: 'Cost', width: 130, render: (_: unknown, l: OldGoldReturnLine) => (l.cost === null ? '—' : formatMoney(l.cost)) },
];

/** Retry stock (sales.oldgold.return) after Inventory refused the lots, and Print voucher (sales.oldgold.print) once posted. */
function ReturnActions({ value: r, onSaved }: { readonly value: OldGoldReturn; readonly onSaved: Saved }) {
  const { has } = usePermissions();
  const { run, busy } = useAction();
  const retry = async () => { const saved = await run(() => oldGoldReturnService.retryStock(r), { success: 'Stock issue requested again.' }); if (saved) onSaved(saved); };
  const print = () => void run(async () => printReturnVoucher(await oldGoldReturnService.print(r.id)));
  if (r.status !== 'Posted') return null;
  return (
    <Space wrap>
      {has(OldGoldPermissions.returnBalance) && r.stockStatus === 'Failed' && (
        <Popconfirm title="Ask Inventory to give the lots out again?" onConfirm={() => void retry()}><Button loading={busy}>Retry stock</Button></Popconfirm>)}
      {has(OldGoldPermissions.print) && <Button icon={<PrinterOutlined />} onClick={print} loading={busy}>Print voucher</Button>}
    </Space>
  );
}

/** A submitted, posted or cancelled return (or a draft the user may not change). */
export function ReturnView({ value: r, onSaved }: { readonly value: OldGoldReturn; readonly onSaved: Saved }) {
  return (
    <div className="flex flex-col gap-4">
      {r.status === 'Submitted' && <Alert type="info" showIcon message="Being posted" description="Waiting for the approval workflow; the return is numbered and posted once approved." />}
      {r.rejectionReason && <Alert type="error" showIcon message="Returned to draft" description={r.rejectionReason} />}
      {r.stockStatus === 'Failed' && <Alert type="warning" showIcon message="Inventory did not give the lots out" description={r.stockMessage} />}
      <ReturnFacts value={r} />
      <ReturnActions value={r} onSaved={onSaved} />
      {r.lines.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...r.lines]} columns={LINE_COLUMNS} scroll={{ x: 700 }} />}
      {r.ledger.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...r.ledger]} columns={LEDGER_COLUMNS} title={() => 'Customer metal ledger'} />}
    </div>
  );
}
