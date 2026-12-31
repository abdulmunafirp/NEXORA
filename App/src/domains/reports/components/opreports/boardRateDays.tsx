import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { BoardRateHistory } from '../../models/stockReportModels';

interface DayRow {
  readonly date: string;
  readonly index: number;
}

/** The end-of-day rate per day (rows) and purity (columns); a carried day is marked. Table view of the chart. */
export function BoardRateDaysTable({ history }: { readonly history: BoardRateHistory }) {
  const rows: DayRow[] = (history.series[0]?.days ?? []).map((d, index) => ({ date: d.date, index }));
  const columns: ColumnsType<DayRow> = [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
    ...history.series.map((s) => ({ key: s.purityId, title: s.purityCode, align: 'right' as const, render: (_: unknown, r: DayRow) => {
      const day = s.days[r.index];
      if (!day || day.rate === null) return '—';
      return <span className="tabular-nums">{formatAmount(day.rate)}{day.carried && <Tag className="ml-1">carried</Tag>}</span>;
    } })),
  ];
  return <Table<DayRow> rowKey={(r) => r.date} size="small" columns={columns} dataSource={rows} scroll={{ x: 'max-content' }} pagination={{ pageSize: 31, showSizeChanger: false }} />;
}
