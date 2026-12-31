import { Button, Drawer, Form, Input, InputNumber } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { InventoryLimits, InventoryPermissions, MAIN_CATEGORY_IMAGES, type MainCategory, type MainCategoryInput } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';
import { StatusButton } from './InventoryList';
import { MasterImages } from './MasterImages';

interface MainCategoryDrawerProps {
  /** The main category to open, or null for a new one. */
  readonly category: MainCategory | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  /** Reloads the list while the drawer stays open. */
  readonly onRefresh: () => void;
}

interface MainCategoryFormProps {
  readonly category: MainCategory | null;
  readonly editable: boolean;
  /** `keepOpen`: saved only to add images to it. */
  readonly onSaved: (saved: MainCategory, keepOpen: boolean) => void;
}

const NEW_MAIN_CATEGORY: Partial<MainCategoryInput> = { sortOrder: 0 };

const toInput = (values: MainCategoryInput): MainCategoryInput => ({ code: values.code.trim(), name: values.name.trim(), sortOrder: values.sortOrder ?? 0 });

function MainCategoryForm({ category, editable, onSaved }: MainCategoryFormProps) {
  const [form] = Form.useForm<MainCategoryInput>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(category ?? NEW_MAIN_CATEGORY), [form, category]);
  const save = (values: MainCategoryInput, keepOpen = false) => {
    const work = () => (category ? inventoryService.updateMainCategory(category, toInput(values)) : inventoryService.createMainCategory(toInput(values)));
    void run(work, { success: 'Main category saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved(r, keepOpen));
  };
  const saveFirst = () => void form.validateFields().then((values) => save(values, true), () => undefined);
  return (
    <div className="flex flex-col gap-6">
      <Form form={form} layout="vertical" onFinish={(values) => save(values)} disabled={!editable || busy}>
        <Form.Item name="code" label="Code" rules={[{ required: true, whitespace: true, message: 'Enter a code, e.g. GOLD.' }]}><Input maxLength={InventoryLimits.code} /></Form.Item>
        <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={InventoryLimits.name} /></Form.Item>
        <Form.Item name="sortOrder" label="Order"><InputNumber min={0} max={9999} precision={0} /></Form.Item>
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
      <MasterImages ownerType={MAIN_CATEGORY_IMAGES} ownerId={category?.id} what="main category" editable={editable} busy={busy} onSaveFirst={saveFirst} />
    </div>
  );
}

/** Create or edit a main category, the upper level of the item categories (InventoryMasters.md §1.10). */
export function MainCategoryDrawer({ category: opened, onClose, onChanged, onRefresh }: MainCategoryDrawerProps) {
  const size = useDrawerSize(560);
  const [created, setCreated] = useState<MainCategory | null>(null);
  const category = created ?? opened;
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  const saved = (result: MainCategory, keepOpen: boolean) => {
    if (!keepOpen) { onChanged(); return; }
    setCreated(result);
    onRefresh();
  };
  const status = category && editable
    ? <StatusButton<MainCategory> item={category} consequence="Its active subcategories must be moved or deactivated first." change={inventoryService.setMainCategoryStatus} onChanged={onChanged} /> : null;
  return (
    <Drawer open title={category ? `${category.code} ${category.name}` : 'New main category'} onClose={onClose} size={size} destroyOnHidden extra={status}>
      <MainCategoryForm category={category} editable={editable} onSaved={saved} />
    </Drawer>
  );
}
