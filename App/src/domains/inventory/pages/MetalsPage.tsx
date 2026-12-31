import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Space } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { ApplyTemplateButton } from '../components/ApplyTemplateButton';
import { METAL_COLUMNS } from '../components/inventoryColumns';
import { InventoryListTable } from '../components/InventoryList';
import { MetalDrawer } from '../components/MetalDrawer';
import { InventoryPermissions, type Metal } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

/** The open drawer: a metal's id, null for a new metal, undefined when closed. */
type Opened = string | null | undefined;

/** Inventory → Metals and purities (InventoryMasters.md §1.2). */
export default function MetalsPage() {
  const { state, reload } = useAsyncData((signal) => inventoryService.metals(signal), []);
  const [opened, setOpened] = useState<Opened>(undefined);
  const canConfigure = usePermissions().has(InventoryPermissions.masterConfigure);
  const metals = state.data;
  const changed = () => { if (opened === null) setOpened(undefined); void reload(); };
  const extra = canConfigure && (
    <Space wrap>
      <ApplyTemplateButton primary={metals?.length === 0} onApplied={() => void reload()} />
      <Button type={metals?.length === 0 ? 'default' : 'primary'} icon={<PlusOutlined />} onClick={() => setOpened(null)}>New metal</Button>
    </Space>
  );
  const current = typeof opened === 'string' ? metals?.find((m) => m.id === opened) ?? null : null;
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Metals and purities" titleExtra={<ScreenHelpButton />} subtitle="The metals the company trades and their purities: which purity carries the daily rate and which are derived from it." />
      <Card>
        <InventoryListTable<Metal> rows={metals} state={state} onRetry={() => void reload()} columns={METAL_COLUMNS} title="Metals" fileName="inventory-metals"
          onRowClick={(m) => setOpened(m.id)} toolbarExtra={extra} emptyText="No metals yet. Apply the inventory template to start." />
      </Card>
      {opened !== undefined && <MetalDrawer metal={current} onClose={() => setOpened(undefined)} onChanged={changed} />}
    </div>
  );
}
