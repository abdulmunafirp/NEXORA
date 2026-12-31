import { Alert, Descriptions, Table } from 'antd';
import { Link } from 'react-router';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { OwnerAttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { BILL_ATTACHMENT_OWNER, PurchasingPermissions, formatMoney, formatWeight, type BillLine, type SupplierBill } from '../models/purchasingModels';
import { ReturnPermissions } from '../models/returnModels';
import { BillStatusTag } from './BillStatusTag';
import { BillReturnsPanel } from './returns/BillReturnsPanel';

type LineColumn = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, l: BillLine) => React.ReactNode };

const TAX_COMPONENTS: readonly { readonly key: keyof BillLine & string; readonly title: string }[] = [
  { key: 'cgstAmount', title: 'CGST' }, { key: 'sgstAmount', title: 'SGST' }, { key: 'utgstAmount', title: 'UTGST' }, { key: 'igstAmount', title: 'IGST' }, { key: 'cessAmount', title: 'Cess' },
];

/** Supplier, dates, branch, location and the totals as the server stored them. */
function BillFacts({ bill }: { readonly bill: SupplierBill }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={bill.status} /></Descriptions.Item>
      <Descriptions.Item label="Supplier">{bill.partyName} ({bill.partyCode}){bill.partyGstin && ` · GSTIN ${bill.partyGstin}`}</Descriptions.Item>
      <Descriptions.Item label="Their bill no.">{bill.supplierBillNo}</Descriptions.Item>
      <Descriptions.Item label="Bill date">{formatAccountingDate(bill.billDate)}</Descriptions.Item>
      <Descriptions.Item label="Due date">{formatAccountingDate(bill.dueDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{bill.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Received into">{bill.locationName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="GST">{bill.gstLabel}{bill.taxOverridden && ' (changed from the default)'}</Descriptions.Item>
      <Descriptions.Item label="Taxable">{formatMoney(bill.taxableAmount)}</Descriptions.Item>
      <Descriptions.Item label="GST amount">{formatMoney(bill.taxAmount)}</Descriptions.Item>
      <Descriptions.Item label="Round-off">{formatMoney(bill.roundOff)}</Descriptions.Item>
      <Descriptions.Item label="Bill total"><b>{formatMoney(bill.totalAmount)}</b></Descriptions.Item>
      {bill.note && <Descriptions.Item label="Note" span={2}>{bill.note}</Descriptions.Item>}
    </Descriptions>
  );
}

/** Approval, posting, the journal (Accounts → Journals) and the stock receipt with its lots. */
function FollowUp({ bill }: { readonly bill: SupplierBill }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      {bill.approvalType && <Descriptions.Item label="Approval">{bill.approvalType === 'purchasing.bill.tax-override' ? 'Supplier bill (tax override)' : 'Supplier bill'}</Descriptions.Item>}
      {bill.approvedBy && <Descriptions.Item label="Approved">{formatDateTime(bill.approvedAt)} · {userLabel(bill.approvedBy)}</Descriptions.Item>}
      {bill.postedAt && <Descriptions.Item label="Posted">{formatDateTime(bill.postedAt)} · {userLabel(bill.postedBy)}</Descriptions.Item>}
      <Descriptions.Item label="Accounts">
        <BillStatusTag status={bill.accountingStatus} />
        {bill.journalNumber && <Link to="/accounts/journals">Journal {bill.journalNumber}</Link>}
        {bill.accountingStatus === 'Failed' && <span> {bill.accountingMessage} — see <Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>}
      </Descriptions.Item>
      <Descriptions.Item label="Stock">
        <BillStatusTag status={bill.stockStatus} />{bill.stockDocumentNumber && <span>Stock received {bill.stockDocumentNumber}</span>}
      </Descriptions.Item>
    </Descriptions>
  );
}

/** Lines with weights, tax code and the lot created from each stock line; a tax component column only when the bill has it. */
function lineColumns(bill: SupplierBill): LineColumn[] {
  const taxes = TAX_COMPONENTS.filter((c) => bill.lines.some((l) => Number(l[c.key]) !== 0));
  return [
    { key: 'lineNo', title: '#', width: 50, render: (_, l) => l.lineNo },
    { key: 'item', title: 'Description', render: (_, l) => <span>{l.description} <span className="text-ink-muted">{l.categoryCode}</span></span> },
    { key: 'gross', title: 'Gross', width: 110, render: (_, l) => formatWeight(l.grossWeight) },
    { key: 'fine', title: 'Fine', width: 110, render: (_, l) => formatWeight(l.fineWeight) },
    { key: 'amount', title: 'Amount', width: 130, render: (_, l) => formatMoney(l.amount) },
    { key: 'tax', title: 'GST code', width: 110, render: (_, l) => l.taxCode ?? '—' },
    ...taxes.map((c) => ({ key: c.key, title: c.title, width: 110, render: (_: unknown, l: BillLine) => formatMoney(Number(l[c.key])) })),
    { key: 'lot', title: 'Lot', width: 140, render: (_, l) => l.lotNumber ?? '—' },
  ];
}

/** A submitted, posted, rejected or cancelled bill (or any bill without the create permission): read-only (SupplierBills.md §1.11). */
export function SupplierBillView({ bill }: { readonly bill: SupplierBill }) {
  const { has } = usePermissions();
  const attachable = (bill.status === 'Submitted' && has(PurchasingPermissions.create)) || (bill.status === 'Posted' && has(PurchasingPermissions.post));
  return (
    <div className="flex flex-col gap-4">
      {bill.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${bill.rejectionReason}`} />}
      {bill.status === 'Submitted' && <Alert type="info" showIcon message="Waiting for approval; the bill is numbered and posted when the approval is complete." />}
      <BillFacts bill={bill} />
      <FollowUp bill={bill} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...bill.lines]} columns={lineColumns(bill)} scroll={{ x: 900 }} />
      <OwnerAttachmentsPanel ownerType={BILL_ATTACHMENT_OWNER} ownerId={bill.id} title="Scanned bill" attachable={attachable} removable={false} />
      {bill.status === 'Posted' && has(ReturnPermissions.view) && <BillReturnsPanel bill={bill} />}
    </div>
  );
}
