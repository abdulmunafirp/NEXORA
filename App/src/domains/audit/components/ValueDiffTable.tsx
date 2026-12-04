import { Empty, Table, type TableColumnsType } from 'antd';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { diffValues, formatValue, type AuditValues, type ValueChange } from '../models/auditModels';

function Cell({ value, changed, tone }: { readonly value: unknown; readonly changed: boolean; readonly tone: 'old' | 'new' }) {
  const tones = { old: 'bg-red-50 text-red-800 line-through', new: 'bg-green-50 text-green-800' } as const;
  const highlight = changed ? tones[tone] : '';
  return <span className={`break-all rounded px-1 ${highlight}`}>{formatValue(value)}</span>;
}

const COLUMNS: TableColumnsType<ValueChange> = [
  { title: 'Field', dataIndex: 'field', width: 160, render: (field: string, row) => (row.changed ? <strong>{field}</strong> : field) },
  { title: 'Previous', dataIndex: 'previous', render: (value: unknown, row) => <Cell value={value} changed={row.changed} tone="old" /> },
  { title: 'New', dataIndex: 'next', render: (value: unknown, row) => <Cell value={value} changed={row.changed} tone="new" /> },
];

/** Field-level diff of previous and new values (AuditTrail.md §1.5); changed fields first and highlighted. */
export function ValueDiffTable({ previous, next }: { readonly previous: AuditValues; readonly next: AuditValues }) {
  const rows = diffValues(previous, next);
  if (rows.length === 0) {
    return <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No values recorded." />;
  }
  return (
    <Table<ValueChange> rowKey="field" size="small" pagination={false} columns={COLUMNS} dataSource={rows}
      scroll={{ y: COMPACT_TABLE_BODY_MAX_HEIGHT }} />
  );
}
