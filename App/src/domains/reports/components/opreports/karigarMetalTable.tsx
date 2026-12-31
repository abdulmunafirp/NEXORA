import { Button, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { KarigarMetal, KarigarMetalRow, KarigarMetalTotal } from '../../models/stockReportModels';
import { Money } from './operationalCells';
import { Weight } from './stockCells';

function bucketColumns<T extends { readonly buckets: readonly number[] }>(labels: readonly string[]): ColumnsType<T> {
  return labels.map((label, i) => ({ key: `b${i}`, title: `${label} days`, width: 110, align: 'right' as const, responsive: ['lg' as const],
    render: (_: unknown, r: T) => <Weight value={r.buckets[i] ?? 0} /> }));
}

function rowColumns(labels: readonly string[], onOpen: (row: KarigarMetalRow) => void): ColumnsType<KarigarMetalRow> {
  return [
    { key: 'party', title: 'Karigar', render: (_: unknown, r) => <Button type="link" className="p-0!" onClick={() => onOpen(r)}>{r.partyName ?? r.partyCode ?? 'Karigar'}</Button> },
    { key: 'metal', title: 'Metal', width: 90, render: (_: unknown, r) => r.metalCode },
    { key: 'fine', title: 'Fine balance', width: 140, align: 'right', render: (_: unknown, r) => <Weight value={Math.abs(r.fineBalance)} /> },
    { key: 'side', title: 'Side', width: 70, render: (_: unknown, r) => (r.side ? <Tag color={r.side === 'Dr' ? 'blue' : 'orange'}>{r.side}</Tag> : '') },
    { key: 'owed', title: 'Owed fine', width: 120, align: 'right', render: (_: unknown, r) => <Weight value={r.owedFine} /> },
    { key: 'value', title: 'Owed value', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.owedValue} /> },
    ...bucketColumns<KarigarMetalRow>(labels),
    { key: 'oldest', title: 'Oldest open issue', width: 140, responsive: ['md'], render: (_: unknown, r) => (r.oldestOpenIssue ? `${formatAccountingDate(r.oldestOpenIssue)} (${r.oldestOpenDays} days)` : '') },
  ];
}

function totalColumns(labels: readonly string[]): ColumnsType<KarigarMetalTotal> {
  return [
    { key: 'metal', title: 'Metal', render: (_: unknown, t) => t.metalCode },
    { key: 'dr', title: 'With karigars (Dr)', width: 150, align: 'right', render: (_: unknown, t) => <Weight value={t.drBalance} /> },
    { key: 'fine', title: 'Net fine balance', width: 150, align: 'right', render: (_: unknown, t) => <Weight value={t.fineBalance} /> },
    { key: 'owed', title: 'Owed fine', width: 120, align: 'right', render: (_: unknown, t) => <Weight value={t.owedFine} /> },
    { key: 'value', title: 'Owed value', width: 130, align: 'right', render: (_: unknown, t) => <Money value={t.owedValue} /> },
    ...bucketColumns<KarigarMetalTotal>(labels),
  ];
}

/** Balances per karigar and metal with the FIFO ageing of the metal with the karigar; a karigar's name opens the entries drawer. */
export function KarigarMetalTable({ data, onOpen }: { readonly data: KarigarMetal; readonly onOpen: (row: KarigarMetalRow) => void }) {
  return (
    <div className="flex flex-col gap-4">
      <Table<KarigarMetalRow> rowKey={(r) => `${r.partyId}|${r.metalId}`} size="small" sticky scroll={{ x: 'max-content' }} columns={rowColumns(data.bucketLabels, onOpen)}
        dataSource={[...data.rows]} pagination={{ pageSize: 50, showSizeChanger: false, showTotal: (n) => `${n} balances` }} />
      <Typography.Title level={5} className="mb-0!">Totals per metal</Typography.Title>
      <Table<KarigarMetalTotal> rowKey={(t) => t.metalId} size="small" pagination={false} columns={totalColumns(data.bucketLabels)} dataSource={[...data.totals]} />
    </div>
  );
}
