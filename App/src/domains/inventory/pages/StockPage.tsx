import { Card, Input, Select, Tabs } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { PieceDrawer } from '../components/stock/PieceDrawer';
import { LotsTab, PiecesTab, SummaryTab } from '../components/stock/StockTabs';
import { StockPermissions } from '../models/stockModels';
import { stockService } from '../services/stockService';

/** Branch filter (the user's branches only; empty = every branch the user may see). */
function BranchFilter({ value, onChange }: { readonly value: string | null; readonly onChange: (unitId: string | null) => void }) {
  const { state } = useAsyncData((signal) => stockService.units(signal), []);
  const options = (state.data ?? []).filter((u) => u.active).map((u) => ({ value: u.id, label: `${u.code} — ${u.name}` }));
  return <Select allowClear placeholder="All branches" value={value ?? undefined} onChange={(v?: string) => onChange(v ?? null)} options={options} style={{ minWidth: 240 }} />;
}

/** Scanner input: a tag no. opens its piece. */
function TagLookup({ onFound }: { readonly onFound: (pieceId: string) => void }) {
  const [tag, setTag] = useState('');
  const { run, busy } = useAction();
  const lookup = (value: string) => {
    if (!value.trim()) return;
    void run(() => stockService.pieceByTag(value)).then((r) => { if (r) { onFound(r.piece.id); setTag(''); } });
  };
  return <Input.Search placeholder="Scan or type a tag no." value={tag} onChange={(e) => setTag(e.target.value)} onSearch={lookup} loading={busy} style={{ maxWidth: 280 }} />;
}

/** Inventory → Stock (StockManagement.md §1.2–§1.4): pieces, lots and the summary of the user's branches. */
export default function StockPage() {
  const [unitId, setUnitId] = useState<string | null>(null);
  const [opened, setOpened] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const canSeeCost = usePermissions().has(StockPermissions.costView);
  const tools = <div className="flex flex-wrap gap-2"><BranchFilter value={unitId} onChange={setUnitId} /><TagLookup onFound={setOpened} /></div>;
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Stock" titleExtra={<ScreenHelpButton />} subtitle="Tagged pieces, untagged and metal lots, and stock per location. Weights and values come from the stock ledger." />
      <Card>
        <Tabs tabBarExtraContent={tools} items={[
          { key: 'pieces', label: 'Pieces', children: <PiecesTab unitId={unitId} canSeeCost={canSeeCost} onOpen={setOpened} version={version} /> },
          { key: 'lots', label: 'Lots', children: <LotsTab unitId={unitId} canSeeCost={canSeeCost} version={version} /> },
          { key: 'summary', label: 'Summary', children: <SummaryTab unitId={unitId} canSeeCost={canSeeCost} version={version} /> },
        ]} />
      </Card>
      {opened && <PieceDrawer pieceId={opened} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)} />}
    </div>
  );
}
