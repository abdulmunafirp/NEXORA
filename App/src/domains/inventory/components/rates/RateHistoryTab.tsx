import { DatePicker, Select, Space } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { BoardRate, Metal, RateHistoryFilter } from '../../models/inventoryModels';
import { boardRateService } from '../../services/inventoryService';
import { RATE_HISTORY_COLUMNS } from '../inventoryColumns';
import { InventoryListTable } from '../InventoryList';
import { BasisRateChart } from './BasisRateChart';

interface HistoryFilterState {
  readonly metalId: string | undefined;
  readonly purityId: string | undefined;
  readonly range: [Dayjs, Dayjs];
}

const toFilter = (f: HistoryFilterState): RateHistoryFilter => ({ metalId: f.metalId, purityId: f.purityId, from: f.range[0].format('YYYY-MM-DD'), to: f.range[1].format('YYYY-MM-DD') });

function Filters({ metals, filter, onChange }: { readonly metals: readonly Metal[]; readonly filter: HistoryFilterState; readonly onChange: (f: HistoryFilterState) => void }) {
  const purities = metals.find((m) => m.id === filter.metalId)?.purities ?? [];
  return (
    <Space wrap>
      <Select allowClear placeholder="All metals" className="min-w-40" value={filter.metalId} aria-label="Metal"
        options={metals.map((m) => ({ value: m.id, label: m.code }))} onChange={(metalId: string | undefined) => onChange({ ...filter, metalId, purityId: undefined })} />
      <Select allowClear placeholder="All purities" className="min-w-40" value={filter.purityId} disabled={!filter.metalId} aria-label="Purity"
        options={purities.map((p) => ({ value: p.id, label: p.code }))} onChange={(purityId: string | undefined) => onChange({ ...filter, purityId })} />
      <DatePicker.RangePicker value={filter.range} format={datePattern()} allowClear={false} onChange={(v) => v?.[0] && v[1] && onChange({ ...filter, range: [v[0], v[1]] })} />
    </Space>
  );
}

/** The basis purity of the chosen metal, charted when the list covers it. */
function chartPurity(metals: readonly Metal[], filter: HistoryFilterState) {
  const metal = metals.find((m) => m.id === filter.metalId);
  const basis = metal?.purities.find((p) => p.isRateBasis);
  if (!metal || !basis || (filter.purityId && filter.purityId !== basis.id)) return null;
  return { id: basis.id, code: `${metal.code} ${basis.code}` };
}

/** Rate history with filters, the basis-rate chart and the audited export (BoardRates.md §1.3). */
export function RateHistoryTab({ metals }: { readonly metals: readonly Metal[] }) {
  const [filter, setFilter] = useState<HistoryFilterState>({ metalId: metals[0]?.id, purityId: undefined, range: [dayjs().subtract(29, 'day'), dayjs()] });
  const { state, reload } = useAsyncData((signal) => boardRateService.history(toFilter(filter), signal), [filter]);
  const basis = chartPurity(metals, filter);
  return (
    <div className="flex flex-col gap-4">
      <Filters metals={metals} filter={filter} onChange={setFilter} />
      {basis && state.data && <BasisRateChart rates={state.data.filter((r) => r.purityId === basis.id)} purityCode={basis.code} />}
      <InventoryListTable<BoardRate> rows={state.data} state={state} onRetry={() => void reload()} columns={RATE_HISTORY_COLUMNS} title="Board rate history" fileName="inventory-board-rates"
        exportRows={() => boardRateService.exportHistory(toFilter(filter))} emptyText="No rates in this period." />
    </div>
  );
}
