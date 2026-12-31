import { Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import type { StockSummary, StockSummaryRow, StockSummaryTotal } from '../../models/stockReportModels';
import { StockValue, Weight } from './stockCells';

const label = (code: string | null, name: string | null, id: string | null) => (code ? [code, name].filter(Boolean).join(' ') : (id ?? ''));

const GROUP_COLUMNS: Readonly<Record<string, ColumnsType<StockSummaryRow>[number]>> = {
  branch: { key: 'branch', title: 'Branch', width: 110, render: (_: unknown, r) => r.unitCode ?? r.unitId },
  location: { key: 'location', title: 'Location', width: 200, render: (_: unknown, r) => label(r.locationCode, r.locationName, r.locationId) },
  mainCategory: { key: 'mainCategory', title: 'Main category', width: 160, render: (_: unknown, r) => r.mainCategoryName ?? r.mainCategoryId ?? 'Not grouped' },
  category: { key: 'category', title: 'Subcategory', width: 220, render: (_: unknown, r) => categoryPath({ name: label(r.categoryCode, r.categoryName, r.categoryId), mainCategoryName: r.mainCategoryName }) },
  purity: { key: 'purity', title: 'Purity', width: 100, render: (_: unknown, r) => r.purityCode ?? r.purityId },
};

/** Pieces, weights and value columns shared by the rows and the totals. */
function figureColumns<T extends StockSummaryTotal | StockSummaryRow>(costHidden: boolean): ColumnsType<T> {
  const columns: ColumnsType<T> = [
    { key: 'pieces', title: 'Pieces', width: 90, align: 'right', render: (_: unknown, r) => r.pieces },
    { key: 'gross', title: 'Gross weight', width: 130, align: 'right', render: (_: unknown, r) => <Weight value={r.grossWeight} /> },
    { key: 'net', title: 'Net weight', width: 130, align: 'right', render: (_: unknown, r) => <Weight value={r.netWeight} /> },
    { key: 'fine', title: 'Fine weight', width: 130, align: 'right', render: (_: unknown, r) => <Weight value={r.fineWeight} /> },
  ];
  return costHidden ? columns : [...columns, { key: 'value', title: 'Value', width: 140, align: 'right', render: (_: unknown, r) => <StockValue value={r.value} /> }];
}

function SubtotalTable({ summary }: { readonly summary: StockSummary }) {
  const first = summary.groupBy[0] ?? 'branch';
  const title = GROUP_COLUMNS[first]?.title as string;
  const columns: ColumnsType<StockSummaryTotal> = [{ key: 'label', title, render: (_: unknown, t) => t.label }, ...figureColumns<StockSummaryTotal>(summary.meta.costHidden)];
  return (
    <Table<StockSummaryTotal> rowKey={(t) => t.id ?? t.label} size="small" pagination={false} columns={columns} dataSource={[...summary.subtotals, summary.total]}
      rowClassName={(t) => (t === summary.total ? 'font-semibold' : '')} title={() => `Sub-totals by ${title.toLowerCase()}`} />
  );
}

/** On-hand stock as of the date in the chosen grouping, with sub-totals per first group and the grand total. */
export function StockSummaryTable({ summary }: { readonly summary: StockSummary }) {
  const columns = [...summary.groupBy.map((g) => GROUP_COLUMNS[g]).filter((c) => c !== undefined), ...figureColumns<StockSummaryRow>(summary.meta.costHidden)];
  return (
    <div className="flex flex-col gap-4">
      {summary.meta.costHidden && <Typography.Text type="secondary">Values are hidden: they need the inventory cost permission.</Typography.Text>}
      <Table<StockSummaryRow> rowKey={(r) => [r.unitId, r.locationId, r.mainCategoryId, r.categoryId, r.purityId].join('|')} size="small" sticky scroll={{ x: 'max-content' }} columns={columns}
        dataSource={[...summary.rows]} pagination={{ pageSize: 50, showSizeChanger: false, showTotal: (n) => `${n} groups` }} />
      <SubtotalTable summary={summary} />
    </div>
  );
}
