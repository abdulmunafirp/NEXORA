import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Tabs } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { LOCATION_COLUMNS, WAREHOUSE_COLUMNS } from '../components/inventoryColumns';
import { InventoryListTable } from '../components/InventoryList';
import { LocationDrawer, WarehouseDrawer } from '../components/LocationDrawers';
import { InventoryPermissions, type Location, type Warehouse } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

type Opened = { readonly kind: 'warehouse' | 'location'; readonly id: string | null } | null;

function useLocationData() {
  return useAsyncData(async (signal) => {
    const [warehouses, locations, units] = await Promise.all([inventoryService.warehouses(signal), inventoryService.locations(signal), inventoryService.units(signal)]);
    return { warehouses, locations, units };
  }, []);
}

type LocationData = ReturnType<typeof useLocationData>;

function Drawers({ opened, data, onClose, onChanged }: { readonly opened: Opened; readonly data: LocationData; readonly onClose: () => void; readonly onChanged: () => void }) {
  const loaded = data.state.data;
  if (!opened || !loaded) return null;
  if (opened.kind === 'warehouse') {
    return <WarehouseDrawer warehouse={loaded.warehouses.find((w) => w.id === opened.id) ?? null} units={loaded.units} onClose={onClose} onChanged={onChanged} />;
  }
  return <LocationDrawer location={loaded.locations.find((l) => l.id === opened.id) ?? null} warehouses={loaded.warehouses} onClose={onClose} onChanged={onChanged} />;
}

/** Inventory → Warehouses and locations (InventoryMasters.md §1.5): branch-scoped, so a branch user sees the branch's rows only. */
export default function LocationsPage() {
  const data = useLocationData();
  const [opened, setOpened] = useState<Opened>(null);
  const canConfigure = usePermissions().has(InventoryPermissions.masterConfigure);
  const reload = () => void data.reload();
  const newButton = (kind: 'warehouse' | 'location', label: string) => canConfigure && <Button type="primary" icon={<PlusOutlined />} disabled={!data.state.data} onClick={() => setOpened({ kind, id: null })}>{label}</Button>;
  const warehouses = <InventoryListTable<Warehouse> rows={data.state.data?.warehouses} state={data.state} onRetry={reload} columns={WAREHOUSE_COLUMNS} title="Warehouses" fileName="inventory-warehouses"
    onRowClick={(w) => setOpened({ kind: 'warehouse', id: w.id })} toolbarExtra={newButton('warehouse', 'New warehouse')} emptyText="No warehouses yet." />;
  const locations = <InventoryListTable<Location> rows={data.state.data?.locations} state={data.state} onRetry={reload} columns={LOCATION_COLUMNS} title="Locations" fileName="inventory-locations"
    onRowClick={(l) => setOpened({ kind: 'location', id: l.id })} toolbarExtra={newButton('location', 'New location')} emptyText="No locations yet: create a warehouse first." />;
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Warehouses and locations" titleExtra={<ScreenHelpButton />} subtitle="Where stock is kept: warehouses of the company and its branches, and the showrooms, safes and karigars inside them." />
      <Card><Tabs items={[{ key: 'warehouses', label: 'Warehouses', children: warehouses }, { key: 'locations', label: 'Locations', children: locations }]} /></Card>
      <Drawers opened={opened} data={data} onClose={() => setOpened(null)} onChanged={() => { setOpened(null); reload(); }} />
    </div>
  );
}
