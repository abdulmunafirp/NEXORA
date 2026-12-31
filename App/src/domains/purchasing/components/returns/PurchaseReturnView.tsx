import { Alert, Button, Descriptions, Popconfirm, Table } from 'antd';
import { Link } from 'react-router';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { formatMoney, formatWeight } from '../../models/purchasingModels';
import { ReturnPermissions, STOCK_STATUS_LABELS, type PurchaseReturn, type ReturnLine } from '../../models/returnModels';
import { returnService } from '../../services/returnService';
import { BillStatusTag } from '../BillStatusTag';

type LineColumn = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, l: ReturnLine) => React.ReactNode };

const LINE_COLUMNS: readonly LineColumn[] = [
  { key: 'lineNo', title: '#', width: 50, render: (_, l) => l.lineNo },
  { key: 'item', title: 'Bill line', render: (_, l) => <span>{l.billLineNo}. {l.description ?? l.categoryCode} <span className="text-ink-muted">{l.lineKind}</span></span> },
  { key: 'stock', title: 'Stock', width: 200, render: (_, l) => (l.tagNumbers.length > 0 ? `Tags ${l.tagNumbers.join(', ')}` : l.lotNumber && `Lot ${l.lotNumber}`) || '—' },
  { key: 'gross', title: 'Gross', width: 110, render: (_, l) => formatWeight(l.grossWeight) },
  { key: 'fine', title: 'Fine', width: 110, render: (_, l) => formatWeight(l.fineWeight) },
  { key: 'amount', title: 'Amount', width: 130, render: (_, l) => formatMoney(l.amount) },
  { key: 'tax', title: 'GST', width: 120, render: (_, l) => formatMoney(l.taxAmount) },
  { key: 'stockValue', title: 'Stock value', width: 130, render: (_, l) => formatMoney(l.stockValue) },
];

/** Bill, supplier, date, reason and totals as the server stored them. */
function ReturnFacts({ value: r }: { readonly value: PurchaseReturn }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={r.status} /></Descriptions.Item>
      <Descriptions.Item label="Against bill">{r.billNumber}</Descriptions.Item>
      <Descriptions.Item label="Supplier">{r.partyName} ({r.partyCode}){r.partyGstin && ` · GSTIN ${r.partyGstin}`}</Descriptions.Item>
      <Descriptions.Item label="Return date">{formatAccountingDate(r.returnDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{r.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Taxable">{formatMoney(r.taxableAmount)}</Descriptions.Item>
      <Descriptions.Item label="GST">{formatMoney(r.taxAmount)}</Descriptions.Item>
      <Descriptions.Item label="Round-off">{formatMoney(r.roundOff)}</Descriptions.Item>
      <Descriptions.Item label="Debit note total"><b>{formatMoney(r.totalAmount)}</b></Descriptions.Item>
      <Descriptions.Item label="Reason" span={2}>{r.reason}</Descriptions.Item>
    </Descriptions>
  );
}

/** Retry stock issue (purchasing.return.post) when Inventory refused the issue. */
function RetryStock({ value, onChanged }: { readonly value: PurchaseReturn; readonly onChanged: (r: PurchaseReturn) => void }) {
  const { run, busy } = useAction();
  const canPost = usePermissions().has(ReturnPermissions.post);
  if (value.stockStatus !== 'Failed' || !canPost) return null;
  const retry = async () => { const r = await run(() => returnService.act(value, 'retry-stock'), { success: 'Stock issue sent to Inventory again.' }); if (r) onChanged(r); };
  return <Popconfirm title="Send the stock issue to Inventory again?" onConfirm={() => void retry()}><Button size="small" loading={busy}>Retry stock issue</Button></Popconfirm>;
}

/** Approval, posting, the stock issue and the journal. */
function FollowUp({ value: r, onChanged }: { readonly value: PurchaseReturn; readonly onChanged: (r: PurchaseReturn) => void }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      {r.approvedBy && <Descriptions.Item label="Approved">{formatDateTime(r.approvedAt)} · {userLabel(r.approvedBy)}</Descriptions.Item>}
      {r.postedAt && <Descriptions.Item label="Posted">{formatDateTime(r.postedAt)} · {userLabel(r.postedBy)}</Descriptions.Item>}
      <Descriptions.Item label="Stock">
        <BillStatusTag status={r.stockStatus} /> {STOCK_STATUS_LABELS[r.stockStatus] !== r.stockStatus && STOCK_STATUS_LABELS[r.stockStatus]}
        {r.stockDocumentNumber && <span> Stock document {r.stockDocumentNumber} · value {formatMoney(r.stockValue)}</span>} <RetryStock value={r} onChanged={onChanged} />
      </Descriptions.Item>
      <Descriptions.Item label="Accounts">
        <BillStatusTag status={r.accountingStatus} />
        {r.journalNumber && <Link to="/accounts/journals">Journal {r.journalNumber}</Link>}
        {r.accountingStatus === 'Failed' && <span> {r.accountingMessage} — see <Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>}
      </Descriptions.Item>
    </Descriptions>
  );
}

/** A submitted, posted, rejected or cancelled return (or any return without the create permission): read-only. */
export function PurchaseReturnView({ value, onChanged }: { readonly value: PurchaseReturn; readonly onChanged: (r: PurchaseReturn) => void }) {
  return (
    <div className="flex flex-col gap-4">
      {value.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${value.rejectionReason}`} />}
      {value.status === 'Submitted' && <Alert type="info" showIcon message="Waiting for approval; the return is numbered and posted when the approval is complete." />}
      {value.stockStatus === 'Failed' && <Alert type="error" showIcon message={`Stock return failed – ${value.stockMessage ?? 'Inventory refused the issue'}`} />}
      <ReturnFacts value={value} />
      <FollowUp value={value} onChanged={onChanged} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...value.lines]} columns={[...LINE_COLUMNS]} scroll={{ x: 900 }} />
    </div>
  );
}
