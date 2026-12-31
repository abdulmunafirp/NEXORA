import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { DesignDrawer } from '../components/DesignDrawer';
import { DESIGN_COLUMNS } from '../components/inventoryColumns';
import { InventoryListTable } from '../components/InventoryList';
import { DESIGN_IMAGES, InventoryPermissions, type Design } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

type Opened = string | null | undefined;

function useDesignData() {
  return useAsyncData(async (signal) => {
    const [designs, categories] = await Promise.all([inventoryService.designs('', signal), inventoryService.categories(signal)]);
    return { designs, categories };
  }, []);
}

/** Inventory → Designs (InventoryMasters.md §1.4). */
export default function DesignsPage() {
  const { state, reload } = useDesignData();
  const [opened, setOpened] = useState<Opened>(undefined);
  const canConfigure = usePermissions().has(InventoryPermissions.masterConfigure);
  const changed = () => { setOpened(undefined); void reload(); };
  const extra = canConfigure && <Button type="primary" icon={<PlusOutlined />} disabled={!state.data} onClick={() => setOpened(null)}>New design</Button>;
  const current = typeof opened === 'string' ? state.data?.designs.find((d) => d.id === opened) ?? null : null;
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Designs" titleExtra={<ScreenHelpButton />} subtitle="Catalogue designs with their category, expected net weight and price overrides." />
      <Card>
        <InventoryListTable<Design> rows={state.data?.designs} state={state} onRetry={() => void reload()} columns={DESIGN_COLUMNS} title="Designs" fileName="inventory-designs"
          exportRows={() => inventoryService.exportDesigns('')} onRowClick={(d) => setOpened(d.id)} toolbarExtra={extra} emptyText="No designs yet." images={{ ownerType: DESIGN_IMAGES, refreshKey: opened ?? '' }} />
      </Card>
      {opened !== undefined && state.data && <DesignDrawer design={current} categories={state.data.categories} onClose={() => setOpened(undefined)} onChanged={changed} onRefresh={() => void reload()} />}
    </div>
  );
}
