import { CalendarOutlined, ReloadOutlined } from '@ant-design/icons';
import { Button, DatePicker, Select, Tooltip } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import type { ReportForm } from '@/domains/reports/models/reportModels';
import type { DashboardFilter } from '../models/dashboardModels';
import { PRESET_LABELS, type DateRange, type RangePreset } from '../models/dateRangePresets';

interface Props {
  readonly form: ReportForm;
  readonly preset: RangePreset;
  readonly presets: readonly RangePreset[];
  readonly filter: DashboardFilter;
  readonly loading: boolean;
  readonly onPreset: (preset: RangePreset) => void;
  readonly onCustom: (range: DateRange) => void;
  readonly onUnits: (ids: readonly string[]) => void;
  readonly onRefresh: () => void;
}

const afterToday = (d: Dayjs) => d.isAfter(dayjs(), 'day');

function CustomRange({ filter, onCustom }: Pick<Props, 'filter' | 'onCustom'>) {
  return (
    <DatePicker.RangePicker allowClear={false} disabledDate={afterToday} value={[dayjs(filter.from), dayjs(filter.to)]} aria-label="Custom date range"
      onChange={(v) => { if (v?.[0] && v[1]) onCustom({ from: v[0].format('YYYY-MM-DD'), to: v[1].format('YYYY-MM-DD') }); }} />
  );
}

/** Dashboard filters in one row (ManagementDashboard.md §1.1, §3): date-range preset or custom range, branches, refresh. */
export function DashboardFilterBar(props: Props) {
  const { form, preset, presets, filter, loading } = props;
  const branches = form.branches.map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }));
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Select className="w-52" value={preset} aria-label="Date range" prefix={<CalendarOutlined />} options={presets.map((p) => ({ value: p, label: PRESET_LABELS[p] }))} onChange={props.onPreset} />
      {preset === 'custom' && <CustomRange filter={filter} onCustom={props.onCustom} />}
      <Select mode="multiple" allowClear maxTagCount="responsive" optionFilterProp="label" className="w-64" options={branches} value={[...filter.unitIds]}
        placeholder={form.companyWide ? 'All branches' : 'All my branches'} aria-label="Branches" onChange={(v: string[]) => props.onUnits(v)} />
      <Tooltip title="Refresh"><Button icon={<ReloadOutlined />} loading={loading} onClick={props.onRefresh} aria-label="Refresh" /></Tooltip>
    </div>
  );
}
