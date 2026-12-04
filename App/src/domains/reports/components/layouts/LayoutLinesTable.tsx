import { Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { LINE_KIND_LABELS, type LayoutIssue, type LayoutLine } from '../../models/layoutModels';
import { orderedLines, selectorSummary, type OrderedLine } from '../../models/layoutTree';
import type { ReportForm } from '../../models/reportModels';

const KIND_COLORS: Readonly<Record<string, string>> = { Heading: 'default', Accounts: 'blue', Total: 'purple', Check: 'red', CurrentProfit: 'gold', NetProfit: 'green', CashMovement: 'cyan' };

interface LayoutLinesTableProps {
  readonly lines: readonly LayoutLine[];
  readonly form: ReportForm | null;
  readonly issues?: readonly LayoutIssue[];
  /** Editor: the selected line and its selection. */
  readonly selected?: string | null;
  readonly onSelect?: (code: string) => void;
}

function columns(form: ReportForm | null, issueCodes: ReadonlySet<string>): ColumnsType<OrderedLine> {
  return [
    {
      key: 'label', title: 'Line', render: (_: unknown, o) => (
        <span style={{ paddingLeft: `${(o.depth - 1) * 18}px` }} className={issueCodes.has(o.line.code) ? 'text-red-600' : ''}>
          {o.line.lineKind === 'Heading' ? <Typography.Text strong>{o.line.label}</Typography.Text> : o.line.label}
        </span>
      ),
    },
    { key: 'code', title: 'Code', width: 170, render: (_: unknown, o) => <Typography.Text code>{o.line.code}</Typography.Text> },
    { key: 'kind', title: 'Kind', width: 140, render: (_: unknown, o) => <Tag color={KIND_COLORS[o.line.lineKind] ?? 'default'}>{LINE_KIND_LABELS[o.line.lineKind] ?? o.line.lineKind}</Tag> },
    { key: 'selector', title: 'Selector / formula', render: (_: unknown, o) => o.line.formula ?? selectorSummary(o.line, form) },
    { key: 'sign', title: 'Sign', width: 90, responsive: ['md'], render: (_: unknown, o) => (o.line.sign === 'Reverse' ? 'Reverse' : 'As is') },
  ];
}

/** The line tree of a layout: indented by depth, kind badge, selector summary, sign and formula; lines with errors in red. */
export function LayoutLinesTable({ lines, form, issues = [], selected = null, onSelect }: LayoutLinesTableProps) {
  const issueCodes = new Set(issues.map((i) => i.lineCode ?? ''));
  return (
    <Table<OrderedLine> rowKey={(o) => o.line.code} size="small" pagination={false} sticky scroll={{ x: 'max-content' }} columns={columns(form, issueCodes)}
      dataSource={orderedLines(lines)} rowClassName={(o) => [o.line.code === selected ? 'ant-table-row-selected' : '', onSelect ? 'cursor-pointer' : ''].join(' ')}
      onRow={(o) => ({ onClick: () => onSelect?.(o.line.code) })} />
  );
}
