import { PlusOutlined, ShopOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Segmented, Skeleton } from 'antd';
import { useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, type TableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { usePartyMasterMode, usePartyMasterTable } from '../hooks/usePartyMasterData';
import { sidePermission } from '../models/mastersPermissions';
import { KARIGAR_SUPPLIER_TYPE, type PartyMasterListItem, type PartySide } from '../models/partyMasterModels';
import { PartyMasterDrawer } from './PartyMasterDrawer';
import { WalkInDialog } from './WalkInDialog';

/** Undefined = drawer closed, null = new party, string = that party. */
type Opened = string | null | undefined;

const SCREEN_TEXT: Readonly<Record<PartySide, { readonly create: string; readonly search: string; readonly empty: string }>> = {
  Customer: { create: 'New customer', search: 'Search code, name or category', empty: 'No customers yet.' },
  Supplier: { create: 'New supplier', search: 'Search code, name or category', empty: 'No suppliers or karigars yet.' },
};

/** "All suppliers" / "Karigars" quick filter: karigars are the suppliers of type job worker. */
function KarigarFilter({ query, onChange }: { readonly query: TableQuery; readonly onChange: (query: TableQuery) => void }) {
  const value = query.filters.supplierType === KARIGAR_SUPPLIER_TYPE ? 'karigars' : 'all';
  const choose = (next: string) => {
    const others = Object.fromEntries(Object.entries(query.filters).filter(([key]) => key !== 'supplierType'));
    onChange({ ...query, pageNumber: 1, filters: next === 'karigars' ? { ...others, supplierType: KARIGAR_SUPPLIER_TYPE } : others });
  };
  return <Segmented value={value} onChange={(v) => choose(String(v))} options={[{ label: 'All suppliers', value: 'all' }, { label: 'Karigars', value: 'karigars' }]} />;
}

/** Customers or suppliers list with its drawer; read-only (with a notice) while the company is still maintained in Phase 2B. */
export function PartyMasterWorkspace({ side }: { readonly side: PartySide }) {
  const mode = usePartyMasterMode();
  if (mode.state.phase === 'failed' && !mode.state.data) return <LoadError error={mode.state.error} onRetry={() => void mode.reload()} />;
  if (!mode.state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
  const migrated = mode.state.data.migrated;
  return (
    <>
      {!migrated && <Alert type="info" showIcon message="Customers and suppliers of this company are still maintained in Phase 2B until the party migration completes." />}
      <PartyList side={side} canWrite={migrated} />
    </>
  );
}

function toolbar(side: PartySide, canCreate: boolean, actions: { readonly create: () => void; readonly walkIn: () => void }, filter: ReactNode) {
  return (
    <>
      {filter}
      {canCreate && side === 'Customer' && <Button icon={<ShopOutlined />} onClick={actions.walkIn}>Create walk-in customer</Button>}
      {canCreate && <Button type="primary" icon={<PlusOutlined />} onClick={actions.create}>{SCREEN_TEXT[side].create}</Button>}
    </>
  );
}

function PartyList({ side, canWrite }: { readonly side: PartySide; readonly canWrite: boolean }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const [walkIn, setWalkIn] = useState(false);
  const { query, setQuery, reset, list, exporter, columns } = usePartyMasterTable(side);
  const { has } = usePermissions();
  const canCreate = canWrite && has(sidePermission(side, 'create'));
  const filter = side === 'Supplier' ? <KarigarFilter query={query} onChange={setQuery} /> : null;
  const extra = toolbar(side, canCreate, { create: () => setOpened(null), walkIn: () => setWalkIn(true) }, filter);
  return (
    <Card>
      {list.state.phase === 'failed' && !list.state.data
        ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
        : <DataTable<PartyMasterListItem> rowKey={(p) => p.id} columns={columns} page={list.state.data} loading={list.state.phase === 'loading'} query={query}
            onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={(p) => setOpened(p.id)} toolbarExtra={extra}
            searchPlaceholder={SCREEN_TEXT[side].search} scrollX={960} emptyText={SCREEN_TEXT[side].empty} />}
      {opened !== undefined && <PartyMasterDrawer partyId={opened} side={side} canWrite={canWrite} onClose={() => setOpened(undefined)} onChanged={() => void list.reload()} />}
      {walkIn && <WalkInDialog onClose={() => setWalkIn(false)} onCreated={(p) => { setWalkIn(false); void list.reload(); setOpened(p.id); }} />}
    </Card>
  );
}
