import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Space, Tabs } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { ApplyTemplateButton } from '../components/ApplyTemplateButton';
import { CategoryDrawer } from '../components/CategoryDrawer';
import { CATEGORY_COLUMNS, MAIN_CATEGORY_COLUMNS } from '../components/inventoryColumns';
import { InventoryListTable } from '../components/InventoryList';
import { MainCategoryDrawer } from '../components/MainCategoryDrawer';
import { useCategoryOptions } from '../hooks/useCategoryOptions';
import { CATEGORY_IMAGES, InventoryPermissions, MAIN_CATEGORY_IMAGES, type Category, type MainCategory } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

type Opened = string | null | undefined;

interface TabProps {
  /** Changes on either tab show on the other one (names, subcategory counts). */
  readonly categories: ReturnType<typeof useCategories>;
  readonly options: ReturnType<typeof useCategoryOptions>;
  readonly onReload: () => void;
}

const useCategories = () => useAsyncData((signal) => inventoryService.categories(signal), []);

function SubcategoriesTab({ categories: { state }, options, onReload }: TabProps) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const canConfigure = usePermissions().has(InventoryPermissions.masterConfigure);
  const changed = () => { setOpened(undefined); onReload(); };
  const extra = canConfigure && (
    <Space wrap>
      {state.data?.length === 0 && <ApplyTemplateButton onApplied={onReload} />}
      <Button type="primary" icon={<PlusOutlined />} disabled={!options.state.data} onClick={() => setOpened(null)}>New category</Button>
    </Space>
  );
  const current = typeof opened === 'string' ? state.data?.find((c) => c.id === opened) ?? null : null;
  return (
    <>
      <InventoryListTable<Category> rows={state.data} state={state} onRetry={onReload} columns={CATEGORY_COLUMNS} title="Item categories" fileName="inventory-categories"
        exportRows={inventoryService.exportCategories} onRowClick={(c) => options.state.data && setOpened(c.id)} toolbarExtra={extra} emptyText="No categories yet. Apply the inventory template to start."
        images={{ ownerType: CATEGORY_IMAGES, refreshKey: opened ?? '' }} />
      {opened !== undefined && options.state.data && <CategoryDrawer category={current} options={options.state.data} onClose={() => setOpened(undefined)} onChanged={changed} onRefresh={onReload} />}
    </>
  );
}

function MainCategoriesTab({ options, onReload }: Pick<TabProps, 'options' | 'onReload'>) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const canConfigure = usePermissions().has(InventoryPermissions.masterConfigure);
  const rows = options.state.data?.mainCategories;
  const changed = () => { setOpened(undefined); onReload(); };
  const extra = canConfigure && (
    <Space wrap>
      {rows?.length === 0 && <ApplyTemplateButton onApplied={onReload} />}
      <Button type="primary" icon={<PlusOutlined />} disabled={!rows} onClick={() => setOpened(null)}>New main category</Button>
    </Space>
  );
  const current = typeof opened === 'string' ? rows?.find((c) => c.id === opened) ?? null : null;
  return (
    <>
      <InventoryListTable<MainCategory> rows={rows} state={options.state} onRetry={onReload} columns={MAIN_CATEGORY_COLUMNS} title="Main categories" fileName="inventory-main-categories"
        onRowClick={(c) => setOpened(c.id)} toolbarExtra={extra} emptyText="No main categories yet, e.g. Gold and Diamond." images={{ ownerType: MAIN_CATEGORY_IMAGES, refreshKey: opened ?? '' }} />
      {opened !== undefined && <MainCategoryDrawer category={current} onClose={() => setOpened(undefined)} onChanged={changed} onRefresh={onReload} />}
    </>
  );
}

/** Inventory → Item categories (InventoryMasters.md §1.3, §1.10): the subcategories and the main categories that group them. */
export default function CategoriesPage() {
  const categories = useCategories();
  const options = useCategoryOptions();
  const reload = () => { void categories.reload(); void options.reload(); };
  const tabs = [
    { key: 'categories', label: 'Subcategories', children: <SubcategoriesTab categories={categories} options={options} onReload={reload} /> },
    { key: 'main', label: 'Main categories', children: <MainCategoriesTab options={options} onReload={reload} /> },
  ];
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Item categories" titleExtra={<ScreenHelpButton />} subtitle="Main categories such as Gold and Diamond, and their subcategories with default metal and purity, making charge, wastage, hallmark charge and HSN / SAC code." />
      <Card><Tabs items={tabs} /></Card>
    </div>
  );
}
