import { Alert, Button, DatePicker, Drawer, Input, InputNumber, Select, Space, Table, Tag } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { InventoryLimits, formatRate, type BoardRate, type Metal, type Purity, type RateEntryRequest, type RateEntryResult } from '../../models/inventoryModels';
import { boardRateService } from '../../services/inventoryService';

interface EnterRatesDrawerProps {
  readonly metals: readonly Metal[];
  readonly onClose: () => void;
  readonly onSaved: (result: RateEntryResult) => void;
}

type Rates = Readonly<Record<string, number | null>>;

interface EntryState {
  readonly metalId: string | undefined;
  readonly rates: Rates;
  readonly effectiveAt: Dayjs | null;
  readonly note: string;
}

const activePurities = (metal: Metal | undefined) => (metal?.purities ?? []).filter((p) => p.active);

function toRequest(entry: EntryState): RateEntryRequest | null {
  if (!entry.metalId) return null;
  const entries = Object.entries(entry.rates).filter((e): e is [string, number] => typeof e[1] === 'number' && e[1] > 0).map(([purityId, ratePerGram]) => ({ purityId, ratePerGram }));
  if (entries.length === 0) return null;
  return { metalId: entry.metalId, effectiveAt: entry.effectiveAt?.toISOString() ?? null, entries, note: entry.note.trim() || null };
}

function hint(purity: Purity): string {
  if (purity.isRateBasis) return 'Basis rate';
  return purity.rateMode === 'Derived' ? 'Leave empty to derive it from the basis' : 'Entered by hand only';
}

function PurityInputs({ purities, rates, onChange }: { readonly purities: readonly Purity[]; readonly rates: Rates; readonly onChange: (rates: Rates) => void }) {
  return (
    <div className="flex flex-col gap-3">
      {purities.map((p) => (
        <div key={p.id} className="grid grid-cols-[7rem_1fr] items-center gap-3">
          <span><b>{p.code}</b> {p.isRateBasis && <Tag color="gold">Basis</Tag>}</span>
          <InputNumber<number> min={0.01} precision={2} prefix="₹" addonAfter="/ g" className="w-full" placeholder={hint(p)} aria-label={`Rate of ${p.code} per gram`}
            value={rates[p.id] ?? null} onChange={(v) => onChange({ ...rates, [p.id]: v })} />
        </div>
      ))}
    </div>
  );
}

const PREVIEW_COLUMNS = [
  { key: 'purity', title: 'Purity', render: (_: unknown, r: BoardRate) => r.purityCode },
  { key: 'rate', title: 'Rate / g', render: (_: unknown, r: BoardRate) => <span className="tabular-nums font-semibold">{formatRate(r.ratePerGram)}</span> },
  { key: 'source', title: 'Source', render: (_: unknown, r: BoardRate) => (r.source === 'Manual' ? 'Entered' : 'Derived from the basis') },
];

function PreviewTable({ result }: { readonly result: RateEntryResult }) {
  const pending = result.status === 'PendingApproval';
  return (
    <div className="flex flex-col gap-2">
      <Alert type={pending ? 'warning' : 'info'} showIcon message={`In force from ${formatDateTime(result.effectiveAt)}${pending ? ' after approval' : ''}. These rows will be stored:`} />
      <Table<BoardRate> rowKey="purityId" size="small" pagination={false} dataSource={[...result.rows]} columns={PREVIEW_COLUMNS} />
    </div>
  );
}

function useEntry() {
  const [entry, setEntry] = useState<EntryState>({ metalId: undefined, rates: {}, effectiveAt: null, note: '' });
  const [preview, setPreview] = useState<RateEntryResult | null>(null);
  const update = (change: Partial<EntryState>) => { setEntry((e) => ({ ...e, ...change })); setPreview(null); };
  return { entry, update, preview, setPreview, request: toRequest(entry) };
}

/** Enter today's rates of one metal: the basis and any manual overrides; the server derives the rest (BoardRates.md §1.1). */
export function EnterRatesDrawer({ metals, onClose, onSaved }: EnterRatesDrawerProps) {
  const { entry, update, preview, setPreview, request } = useEntry();
  const { run, busy } = useAction();
  const metal = metals.find((m) => m.id === entry.metalId);
  const metalOptions = metals.filter((m) => m.active && activePurities(m).length > 0).map((m) => ({ value: m.id, label: `${m.code} — ${m.name}` }));
  const showPreview = () => request && void run(() => boardRateService.preview(request)).then((r) => r && setPreview(r));
  const save = () => request && void run(() => boardRateService.enter(request), { success: 'Rates saved.' }).then((r) => r && onSaved(r));
  const footer = <Space><Button onClick={showPreview} disabled={!request} loading={busy}>Preview</Button><Button type="primary" onClick={save} disabled={!preview} loading={busy}>Save rates</Button></Space>;
  return (
    <Drawer open title="Enter board rates" onClose={onClose} size={useDrawerSize(600)} destroyOnHidden footer={footer}>
      <div className="flex flex-col gap-4">
        <Select placeholder="Metal" options={metalOptions} value={entry.metalId ?? null} onChange={(metalId: string) => update({ metalId, rates: {} })} aria-label="Metal" />
        {metal && <PurityInputs purities={activePurities(metal)} rates={entry.rates} onChange={(rates) => update({ rates })} />}
        <DatePicker showTime className="w-full" value={entry.effectiveAt} onChange={(effectiveAt) => update({ effectiveAt })} placeholder="In force from (empty: now)" aria-label="In force from" />
        <Input.TextArea rows={2} maxLength={InventoryLimits.rateNote} value={entry.note} onChange={(e) => update({ note: e.target.value })} placeholder="Note (optional)" aria-label="Note" />
        {preview && <PreviewTable result={preview} />}
      </div>
    </Drawer>
  );
}
