import { Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import type { CategoryFigures, MainCategoryTotal } from '../../models/operationalReportModels';
import { Money } from './operationalCells';

interface Row {
  readonly key: string;
  readonly label: string;
  readonly figures: CategoryFigures;
  readonly children?: Row[];
}

const toRow = (m: MainCategoryTotal): Row => ({
  key: m.id ?? 'none', label: m.name ?? m.code ?? 'Not grouped', figures: m.figures,
  children: m.subcategories.map((c) => ({ key: `${m.id ?? 'none'}:${c.id ?? c.code}`, label: c.name ? `${c.name} (${c.code})` : c.code, figures: c.figures })),
});

type Figure = Exclude<keyof CategoryFigures, 'lines'>;

const FIGURES: readonly { readonly key: Figure; readonly title: string; readonly show: (value: number) => React.ReactNode }[] = [
  { key: 'pieces', title: 'Pieces', show: String },
  { key: 'grossWeight', title: 'Gross weight', show: formatWeight },
  { key: 'netWeight', title: 'Net weight', show: formatWeight },
  { key: 'fineWeight', title: 'Fine weight', show: formatWeight },
  { key: 'taxable', title: 'Taxable', show: (v) => <Money value={v} /> },
  { key: 'tax', title: 'Tax', show: (v) => <Money value={v} /> },
  { key: 'total', title: 'Total', show: (v) => <Money value={v} /> },
];

/** Columns of the figures the report has (an order line has only its estimated net weight). */
function columnsOf(rows: readonly Row[]): ColumnsType<Row> {
  const shown = FIGURES.filter((f) => rows.some((r) => r.figures[f.key] !== null));
  return [
    { key: 'label', title: 'Main category / subcategory', render: (_: unknown, r) => r.label },
    { key: 'lines', title: 'Lines', width: 80, align: 'right', render: (_: unknown, r) => r.figures.lines },
    ...shown.map((f): ColumnsType<Row>[number] => ({
      key: f.key, title: f.title, width: 130, align: 'right', render: (_: unknown, r) => { const v = r.figures[f.key]; return v === null ? '' : f.show(v); },
    })),
  ];
}

/** Totals per main category with their subcategories, over the lines of the whole filtered set (not only the page). */
export function CategoryTotalsTable({ totals, note }: { readonly totals: readonly MainCategoryTotal[]; readonly note: string }) {
  if (totals.length === 0) return null;
  const rows = totals.map(toRow);
  return (
    <Table<Row> className="mt-4" rowKey="key" size="small" pagination={false} scroll={{ x: 'max-content' }} columns={columnsOf(rows)} dataSource={rows}
      expandable={{ defaultExpandAllRows: true }} rowClassName={(r) => (r.children ? 'font-semibold' : '')}
      title={() => <>Totals by category <Typography.Text type="secondary">{note}</Typography.Text></>} />
  );
}
