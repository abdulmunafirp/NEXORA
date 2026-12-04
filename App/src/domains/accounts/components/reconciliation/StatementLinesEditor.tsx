import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, DatePicker, Input, InputNumber, Table, Typography } from 'antd';
import dayjs from 'dayjs';
import { datePattern, formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { StatementLineDraft } from '../../hooks/useReconciliationEditor';
import { formatAmount } from '../../models/amountFormat';
import { ReconciliationLimits } from '../../models/reconciliationModels';

interface StatementLinesEditorProps {
  readonly lines: readonly StatementLineDraft[];
  readonly editable: boolean;
  readonly onChange: (lines: StatementLineDraft[]) => void;
  readonly onAdd: () => void;
}

type Update = (key: string, patch: Partial<StatementLineDraft>) => void;

/** Date, description and signed amount; inputs while editable, text otherwise; a remove button per line. */
function statementLineColumns(editable: boolean, update: Update, remove: (key: string) => void) {
  const columns = [
    {
      key: 'date', title: 'Date', width: 150,
      render: (_: unknown, l: StatementLineDraft) => (editable
        ? <DatePicker size="small" allowClear={false} format={datePattern()} value={dayjs(l.date)} onChange={(d) => d && update(l.key, { date: d.format('YYYY-MM-DD') })} aria-label="Statement line date" />
        : formatAccountingDate(l.date)),
    },
    {
      key: 'description', title: 'Description',
      render: (_: unknown, l: StatementLineDraft) => (editable
        ? <Input size="small" maxLength={ReconciliationLimits.description} value={l.description} onChange={(e) => update(l.key, { description: e.target.value })} aria-label="Statement line description" />
        : l.description),
    },
    {
      key: 'amount', title: 'Amount (+ in, − out)', width: 170, align: 'right' as const,
      render: (_: unknown, l: StatementLineDraft) => (editable
        ? <InputNumber size="small" className="w-full" value={l.amount} onChange={(v) => update(l.key, { amount: v })} aria-label="Statement line amount" />
        : formatAmount(l.amount)),
    },
  ];
  const removeColumn = { key: 'remove', width: 50, render: (_: unknown, l: StatementLineDraft) => <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label="Remove line" onClick={() => remove(l.key)} /> };
  return editable ? [...columns, removeColumn] : columns;
}

/** Statement-only lines (bank charges, interest not yet booked): informational, booked later by a voucher. */
export function StatementLinesEditor({ lines, editable, onChange, onAdd }: StatementLinesEditorProps) {
  const update: Update = (key, patch) => onChange(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const columns = statementLineColumns(editable, update, (key) => onChange(lines.filter((x) => x.key !== key)));
  return (
    <div className="flex flex-col gap-2">
      <Typography.Text type="secondary">Items on the statement that are not in the books yet. They do not change the difference: book them with a voucher and clear them in a later reconciliation.</Typography.Text>
      <Table<StatementLineDraft> rowKey="key" size="small" pagination={false} columns={columns} dataSource={[...lines]} locale={{ emptyText: 'No statement-only lines.' }} scroll={{ x: 600 }} />
      {editable && lines.length < ReconciliationLimits.statementLines && <Button icon={<PlusOutlined />} onClick={onAdd} className="self-start">Add statement line</Button>}
    </div>
  );
}
