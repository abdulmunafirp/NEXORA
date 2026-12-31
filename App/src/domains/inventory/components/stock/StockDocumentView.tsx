import { Alert, Descriptions, Table } from 'antd';
import { Link } from 'react-router';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { formatMoney, formatWeight, type StockDocument, type StockDocumentLine, type StockPreview } from '../../models/stockModels';
import { StatusTag } from './StatusTag';

/** Approval, posting and accounting facts; the journal links to Accounts → Journals. */
export function DocumentFacts({ document }: { readonly document: StockDocument }) {
  const accounting = document.accounting[0];
  return (
    <Descriptions size="small" bordered column={2}>
      <Descriptions.Item label="Status"><StatusTag status={document.status} /></Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(document.documentDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{document.unitName}</Descriptions.Item>
      {document.targetLocationName && <Descriptions.Item label="To">{document.targetLocationName}</Descriptions.Item>}
      {document.sourceLocationName && <Descriptions.Item label="Location">{document.sourceLocationName}</Descriptions.Item>}
      {document.totalValue !== null && <Descriptions.Item label="Value">{formatMoney(document.totalValue)}</Descriptions.Item>}
      {document.approvedBy && <Descriptions.Item label="Approved by">{userLabel(document.approvedBy)}</Descriptions.Item>}
      {document.postedAt && <Descriptions.Item label="Posted">{formatDateTime(document.postedAt)} · {userLabel(document.postedBy)}</Descriptions.Item>}
      {document.receivedBy && <Descriptions.Item label="Received by">{userLabel(document.receivedBy)}</Descriptions.Item>}
      {document.accountingStatus !== 'NotRequired' && (
        <Descriptions.Item label="Accounts" span={2}>
          <StatusTag status={document.accountingStatus} />
          {accounting?.journalNumber && <Link to="/accounts/journals">Journal {accounting.journalNumber}</Link>}
          {accounting?.status === 'Failed' && <span> {accounting.reasonCode}: {accounting.message} — see <Link to="/accounts/posting-exceptions">Posting exceptions</Link></span>}
        </Descriptions.Item>
      )}
      {document.reason && <Descriptions.Item label="Reason" span={2}>{document.reason}</Descriptions.Item>}
    </Descriptions>
  );
}

const lineItem = (l: StockDocumentLine) => l.tagNo ?? l.lotNo ?? l.description ?? '—';

/** The lines of a saved document as the server fixed them (weights and values at posting). */
export function DocumentLines({ document, canSeeCost }: { readonly document: StockDocument; readonly canSeeCost: boolean }) {
  const columns = [
    { key: 'lineNo', title: '#', width: 50, render: (_: unknown, l: StockDocumentLine) => l.lineNo },
    { key: 'direction', title: 'In / out', width: 80, render: (_: unknown, l: StockDocumentLine) => l.direction },
    { key: 'item', title: 'Item', render: (_: unknown, l: StockDocumentLine) => lineItem(l) },
    { key: 'category', title: 'Category', width: 130, render: (_: unknown, l: StockDocumentLine) => `${l.categoryCode ?? ''} ${l.purityCode ?? ''}` },
    { key: 'gross', title: 'Gross', width: 120, render: (_: unknown, l: StockDocumentLine) => formatWeight(l.grossWeight ?? l.countedGrossWeight) },
    { key: 'fine', title: 'Fine', width: 120, render: (_: unknown, l: StockDocumentLine) => formatWeight(l.fineWeight) },
    ...(canSeeCost ? [{ key: 'value', title: 'Value', width: 130, render: (_: unknown, l: StockDocumentLine) => formatMoney(l.costValue) }] : []),
  ];
  return <Table rowKey="lineNo" size="small" pagination={false} dataSource={[...document.lines]} columns={columns} scroll={{ x: 700 }} />;
}

/** The server preview: weights, values and the melt outcome, before anything is saved or posted. */
export function PreviewResult({ preview }: { readonly preview: StockPreview }) {
  const melt = preview.melt;
  return (
    <div className="flex flex-col gap-2">
      <Table rowKey="lineNo" size="small" pagination={false} dataSource={[...preview.lines]} scroll={{ x: 600 }} columns={[
        { key: 'lineNo', title: '#', width: 50, dataIndex: 'lineNo' },
        { key: 'code', title: 'Item', render: (_, l) => l.code ?? `${l.kind} (new)` },
        { key: 'category', title: 'Category', dataIndex: 'categoryCode', width: 120 },
        { key: 'gross', title: 'Gross', width: 120, render: (_, l) => formatWeight(l.grossWeight) },
        { key: 'fine', title: 'Fine', width: 120, render: (_, l) => formatWeight(l.fineWeight) },
        { key: 'value', title: 'Value', width: 130, render: (_, l) => formatMoney(l.value) },
      ]} />
      {preview.totalValue !== null && <b>Total value {formatMoney(preview.totalValue)}</b>}
      {melt && <Alert type="info" showIcon message={`Inputs ${formatWeight(melt.inputFine)} fine · output ${formatWeight(melt.outputFine)} fine · loss ${formatWeight(melt.lossFine)}${melt.lossValue !== null ? ` valued ${formatMoney(melt.lossValue)} (output ${formatMoney(melt.outputValue)})` : ''}`} />}
    </div>
  );
}
