import { Alert, Descriptions, Table } from 'antd';
import { Link } from 'react-router';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { MODE_LABELS, type PaymentAllocation, type SupplierPayment } from '../models/paymentModels';
import { formatMoney } from '../models/purchasingModels';
import { BillStatusTag } from './BillStatusTag';

type AllocationColumn = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, a: PaymentAllocation) => React.ReactNode };

const ALLOCATION_COLUMNS: readonly AllocationColumn[] = [
  { key: 'bill', title: 'Bill', render: (_, a) => <span><b>{a.documentRef}</b>{a.supplierBillNo && <span className="block text-ink-muted">{a.supplierBillNo}</span>}</span> },
  { key: 'due', title: 'Due', width: 120, render: (_, a) => formatAccountingDate(a.dueDate) },
  { key: 'outstanding', title: 'Outstanding', width: 140, render: (_, a) => formatMoney(a.outstandingAmount) },
  { key: 'discount', title: 'Early discount', width: 150, render: (_, a) => `${formatMoney(a.discountAmount)}${a.discountOverridden ? ' (changed)' : ''}` },
  { key: 'amount', title: 'Allocated', width: 140, render: (_, a) => formatMoney(a.amount) },
];

/** Supplier, date, mode, account, instrument and the totals as the server stored them. */
function PaymentFacts({ payment: p }: { readonly payment: SupplierPayment }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={p.status} /></Descriptions.Item>
      <Descriptions.Item label="Supplier">{p.partyName} ({p.partyCode})</Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(p.paymentDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{p.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Mode">{MODE_LABELS[p.mode]}{p.instrumentNo && ` ${p.instrumentNo}`}{p.instrumentDate && ` · ${formatAccountingDate(p.instrumentDate)}`}</Descriptions.Item>
      <Descriptions.Item label="Paid from">{p.bankAccountName}</Descriptions.Item>
      <Descriptions.Item label="Paying"><b>{formatMoney(p.paidAmount)}</b></Descriptions.Item>
      <Descriptions.Item label="Early discount">{formatMoney(p.discountAmount)}</Descriptions.Item>
      <Descriptions.Item label="Allocated">{formatMoney(p.allocatedAmount)}</Descriptions.Item>
      <Descriptions.Item label="Advance">{formatMoney(p.advanceAmount)}</Descriptions.Item>
      {p.note && <Descriptions.Item label="Note" span={2}>{p.note}</Descriptions.Item>}
    </Descriptions>
  );
}

/** Approval, posting and the journal (Accounts → Journals); a failed posting links to the posting exceptions. */
function FollowUp({ payment: p }: { readonly payment: SupplierPayment }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      {p.approvedBy && <Descriptions.Item label="Approved">{formatDateTime(p.approvedAt)} · {userLabel(p.approvedBy)}</Descriptions.Item>}
      {p.postedAt && <Descriptions.Item label="Posted">{formatDateTime(p.postedAt)} · {userLabel(p.postedBy)}</Descriptions.Item>}
      <Descriptions.Item label="Accounts" span={2}>
        <BillStatusTag status={p.accountingStatus} />
        {p.journalNumber && <Link to="/accounts/journals">Journal {p.journalNumber}</Link>}
        {p.accountingStatus === 'Failed' && <span> {p.accountingMessage} — see <Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>}
      </Descriptions.Item>
    </Descriptions>
  );
}

/** A submitted, posted, rejected or cancelled payment (or any payment without the create permission): read-only. */
export function SupplierPaymentView({ payment }: { readonly payment: SupplierPayment }) {
  return (
    <div className="flex flex-col gap-4">
      {payment.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${payment.rejectionReason}`} />}
      {payment.status === 'Submitted' && <Alert type="info" showIcon message="Waiting for approval; the payment is numbered and posted when the approval is complete." />}
      <PaymentFacts payment={payment} />
      <FollowUp payment={payment} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...payment.allocations]} columns={[...ALLOCATION_COLUMNS]} scroll={{ x: 700 }}
        locale={{ emptyText: 'No allocations: the whole payment is an advance.' }} />
    </div>
  );
}
