import { Card, Descriptions, Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import type { GstSummary, GstSummaryRow, GstTotals } from '../../models/operationalReportModels';
import { Money, SupplyTags } from './operationalCells';

const SECTION_LABELS: Readonly<Record<string, string>> = { CreditNotes: 'Credit note', DebitNotes: 'Debit note', Output: 'Output', Input: 'Input' };

/** The key of a row: rate, HSN + rate or state + rate (a state without a name is the branch's own state). */
function keyText(r: GstSummaryRow): string {
  if (r.hsnCode) return `${r.hsnCode} @ ${r.ratePercent}%`;
  if (r.stateCode) return `${r.stateCode} ${r.stateName ?? '(own state)'} @ ${r.ratePercent}%`;
  return `${r.ratePercent}%`;
}

const COLUMNS: ColumnsType<GstSummaryRow> = [
  { key: 'section', title: 'Section', width: 110, render: (_: unknown, r) => SECTION_LABELS[r.section] ?? r.section },
  { key: 'key', title: 'Group', render: (_: unknown, r) => keyText(r) },
  { key: 'supply', title: 'Supply', width: 200, render: (_: unknown, r) => <SupplyTags b2b={r.b2b} interState={r.interState} /> },
  { key: 'documents', title: 'Documents', width: 100, align: 'right', render: (_: unknown, r) => r.documents },
  { key: 'taxable', title: 'Taxable', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.taxable} /> },
  { key: 'cgst', title: 'CGST', width: 120, align: 'right', render: (_: unknown, r) => <Money value={r.cgst} /> },
  { key: 'sgst', title: 'SGST / UTGST', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.sgst + r.utgst} /> },
  { key: 'igst', title: 'IGST', width: 120, align: 'right', render: (_: unknown, r) => <Money value={r.igst} /> },
  { key: 'cess', title: 'Cess', width: 100, align: 'right', responsive: ['lg'], render: (_: unknown, r) => <Money value={r.cess} /> },
  { key: 'tax', title: 'Tax', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.tax} /> },
];

const rowKey = (r: GstSummaryRow) => `${r.section}|${r.ratePercent}|${r.hsnCode ?? ''}|${r.stateCode ?? ''}|${r.b2b}|${r.interState}`;

function Section({ title, rows, total }: { readonly title: string; readonly rows: readonly GstSummaryRow[]; readonly total: GstTotals | null }) {
  return (
    <Card size="small" title={title} extra={total ? `Tax ${formatAmount(total.tax)} on ${formatAmount(total.taxable)}` : null}>
      <Table<GstSummaryRow> rowKey={rowKey} size="small" scroll={{ x: 'max-content' }} columns={COLUMNS} dataSource={[...rows]} pagination={false} />
    </Card>
  );
}

function NetCard({ net }: { readonly net: GstTotals }) {
  return (
    <Card size="small" title="Net tax (output − input, information only)">
      <Descriptions size="small" column={{ xs: 1, md: 3, xl: 6 }} items={[
        { key: 'c', label: 'CGST', children: formatAmount(net.cgst) }, { key: 's', label: 'SGST', children: formatAmount(net.sgst) },
        { key: 'u', label: 'UTGST', children: formatAmount(net.utgst) }, { key: 'i', label: 'IGST', children: formatAmount(net.igst) },
        { key: 'x', label: 'Cess', children: formatAmount(net.cess) }, { key: 't', label: 'Total', children: formatAmount(net.tax) },
      ]} />
    </Card>
  );
}

/** Output (sales) and input (purchases) tax per group, the credit / debit notes and the net per head (OperationalReports.md §2.3). */
export function GstSummaryTables({ summary }: { readonly summary: GstSummary }) {
  return (
    <div className="flex flex-col gap-4">
      <Section title="Output tax (sales less returns)" rows={summary.output} total={summary.outputTotal} />
      <Section title="Input tax (purchases less returns)" rows={summary.input} total={summary.inputTotal} />
      {summary.notes.length > 0 && <Section title="Credit and debit notes" rows={summary.notes} total={null} />}
      <NetCard net={summary.net} />
    </div>
  );
}
