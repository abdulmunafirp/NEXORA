import { BarChartOutlined, TableOutlined } from '@ant-design/icons';
import { Card, Segmented, Typography } from 'antd';
import { useState, type ReactNode } from 'react';

interface ChartCardProps {
  readonly title: string;
  readonly subtitle?: ReactNode;
  readonly summary?: ReactNode;
  readonly chart: ReactNode;
  readonly table: ReactNode;
  readonly footer?: ReactNode;
}

const VIEW_OPTIONS = [
  { value: 'chart', icon: <BarChartOutlined />, title: 'Chart' },
  { value: 'table', icon: <TableOutlined />, title: 'Table' },
];

/** Card header: title, a muted subtitle and the chart / table switch. */
function Header({ title, subtitle, view, onView }: { readonly title: string; readonly subtitle?: ReactNode; readonly view: string; readonly onView: (v: 'chart' | 'table') => void }) {
  return (
    <div className="flex items-start justify-between gap-3">
      <div className="min-w-0">
        <Typography.Title level={5} className="mb-0!">{title}</Typography.Title>
        {subtitle && <Typography.Text type="secondary" className="text-xs">{subtitle}</Typography.Text>}
      </div>
      <Segmented size="small" value={view} onChange={(v) => onView(v as 'chart' | 'table')} options={VIEW_OPTIONS} aria-label={`Show ${title} as chart or table`} />
    </div>
  );
}

/** A dashboard chart card with a table view (exact figures, screen readers) behind a chart / table switch. */
export function ChartCard({ title, subtitle, summary, chart, table, footer }: ChartCardProps) {
  const [view, setView] = useState<'chart' | 'table'>('chart');
  return (
    <Card className="h-full" styles={{ body: { display: 'flex', flexDirection: 'column', gap: 16, height: '100%' } }}>
      <Header title={title} subtitle={subtitle} view={view} onView={setView} />
      {summary}
      <div className="min-h-0 flex-1">{view === 'chart' ? chart : table}</div>
      {footer}
    </Card>
  );
}
