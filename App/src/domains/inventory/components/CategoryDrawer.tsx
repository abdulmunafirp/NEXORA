import { Button, Checkbox, Drawer, Form, Input, InputNumber, Select, type FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { hasMetal, hsnOptions, needsSac, purityOptions, taxCodeOptions, type CategoryOptions } from '../hooks/useCategoryOptions';
import {
  CATEGORY_IMAGES, CATEGORY_KINDS, InventoryLimits, InventoryPermissions, MAKING_BASES, type Category, type CategoryInput, type CategoryKind, type MakingBasis,
} from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';
import { StatusButton } from './InventoryList';
import { MasterImages } from './MasterImages';

interface CategoryDrawerProps {
  /** The category to open, or null for a new one. */
  readonly category: Category | null;
  readonly options: CategoryOptions;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  /** Reloads the list while the drawer stays open. */
  readonly onRefresh: () => void;
}

const NEW_CATEGORY: Partial<CategoryInput> = { kind: 'Jewellery', makingBasis: 'PerGram', makingValue: 0, wastagePercent: 0, hallmarkCharge: 0, huidRequired: true, sortOrder: 0 };

/** Empty optional fields become null; Stone and Service carry no metal, Service no wastage or hallmark. */
function toInput(values: CategoryInput): CategoryInput {
  const metal = hasMetal(values.kind);
  const service = values.kind === 'Service';
  return {
    ...values, code: values.code.trim(), name: values.name.trim(), metalId: metal ? values.metalId ?? null : null, purityId: metal ? values.purityId ?? null : null,
    wastagePercent: service ? 0 : values.wastagePercent, hallmarkCharge: service ? 0 : values.hallmarkCharge, huidRequired: values.kind === 'Jewellery' && values.huidRequired,
    hsnCode: values.hsnCode?.trim() || null, taxCodeId: values.taxCodeId ?? null, mainCategoryId: values.mainCategoryId ?? null,
  };
}

function MainCategoryField({ options, category }: { readonly options: CategoryOptions; readonly category: Category | null }) {
  const choices = options.mainCategories.filter((m) => m.active || m.id === category?.mainCategoryId).map((m) => ({ value: m.id, label: m.name }));
  return (
    <Form.Item name="mainCategoryId" label="Main category" extra="Groups it under e.g. Gold or Diamond. Main categories are kept on their own tab.">
      <Select allowClear showSearch optionFilterProp="label" options={choices} placeholder="Not grouped" notFoundContent="No active main category" />
    </Form.Item>
  );
}

function MetalFields({ form, options, category }: { readonly form: FormInstance<CategoryInput>; readonly options: CategoryOptions; readonly category: Category | null }) {
  const metalId = Form.useWatch<string | null | undefined>('metalId', form);
  const metals = options.metals.filter((m) => m.active || m.id === category?.metalId).map((m) => ({ value: m.id, label: `${m.code} — ${m.name}` }));
  return (
    <div className="grid gap-x-4 sm:grid-cols-2">
      <Form.Item name="metalId" label="Metal" rules={[{ required: true, message: 'Choose the metal.' }]}><Select options={metals} onChange={() => form.setFieldValue('purityId', undefined)} /></Form.Item>
      <Form.Item name="purityId" label="Default purity" rules={[{ required: true, message: 'Choose the purity.' }]}><Select options={purityOptions(options.metals, metalId, category?.purityId)} /></Form.Item>
    </div>
  );
}

function PricingFields({ kind, basis }: { readonly kind: CategoryKind | undefined; readonly basis: MakingBasis | undefined }) {
  const percent = basis === 'PercentOfMetal';
  return (
    <div className="grid gap-x-4 sm:grid-cols-2">
      <Form.Item name="makingBasis" label="Making charge" rules={[{ required: true }]}><Select options={[...MAKING_BASES]} /></Form.Item>
      <Form.Item name="makingValue" label={percent ? 'Making %' : 'Making value (₹)'} rules={[{ required: true, type: 'number', min: 0, ...(percent ? { max: 100 } : {}), message: percent ? 'Between 0 and 100.' : 'Zero or more.' }]}>
        <InputNumber min={0} {...(percent ? { max: 100 } : {})} precision={2} className="w-full" />
      </Form.Item>
      {kind !== 'Service' && <Form.Item name="wastagePercent" label="Wastage %" rules={[{ required: true, type: 'number', min: 0, max: 100, message: 'Between 0 and 100.' }]}><InputNumber min={0} max={100} precision={2} className="w-full" /></Form.Item>}
      {kind !== 'Service' && <Form.Item name="hallmarkCharge" label="Hallmark charge (₹)" rules={[{ required: true, type: 'number', min: 0, message: 'Zero or more.' }]}><InputNumber min={0} precision={2} className="w-full" /></Form.Item>}
    </div>
  );
}

function TaxFields({ kind, options, category }: { readonly kind: CategoryKind | undefined; readonly options: CategoryOptions; readonly category: Category | null }) {
  const label = needsSac(kind) ? 'SAC code' : 'HSN code';
  const extra = 'Optional now; sales and purchases need it. Tax is worked out by Accounting Configuration, never here.';
  if (!options.tax) return <Form.Item name="hsnCode" label={label} extra={extra}><Input maxLength={8} inputMode="numeric" /></Form.Item>;
  return (
    <div className="grid gap-x-4 sm:grid-cols-2">
      <Form.Item name="hsnCode" label={label} extra={extra}><Select allowClear showSearch optionFilterProp="label" options={hsnOptions(options.tax, kind, category?.hsnCode)} notFoundContent="No active code of this kind in Tax codes" /></Form.Item>
      <Form.Item name="taxCodeId" label="Tax code override" extra="Leave empty to use the HSN / SAC default."><Select allowClear showSearch optionFilterProp="label" options={taxCodeOptions(options.tax, kind, category?.taxCodeId)} /></Form.Item>
    </div>
  );
}

interface CategoryFormProps {
  readonly category: Category | null;
  readonly options: CategoryOptions;
  readonly editable: boolean;
  /** `keepOpen`: saved only to add images to it. */
  readonly onSaved: (saved: Category, keepOpen: boolean) => void;
}

function CategoryFields({ form, category, options }: Pick<CategoryFormProps, 'category' | 'options'> & { readonly form: FormInstance<CategoryInput> }) {
  const kind = Form.useWatch<CategoryKind | undefined>('kind', form);
  const basis = Form.useWatch<MakingBasis | undefined>('makingBasis', form);
  return (
    <>
      <MainCategoryField options={options} category={category} />
      <div className="grid gap-x-4 sm:grid-cols-2">
        <Form.Item name="code" label="Code" rules={[{ required: true, whitespace: true, message: 'Enter a code, e.g. GOLD-CHAIN.' }]}><Input maxLength={InventoryLimits.code} /></Form.Item>
        <Form.Item name="kind" label="Kind" rules={[{ required: true }]}><Select options={[...CATEGORY_KINDS]} onChange={() => form.setFieldsValue({ hsnCode: null, taxCodeId: null })} /></Form.Item>
      </div>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={InventoryLimits.name} /></Form.Item>
      {hasMetal(kind) && <MetalFields form={form} options={options} category={category} />}
      <PricingFields kind={kind} basis={basis} />
      {kind === 'Jewellery' && <Form.Item name="huidRequired" valuePropName="checked"><Checkbox>HUID required at sale</Checkbox></Form.Item>}
      <TaxFields kind={kind} options={options} category={category} />
      <Form.Item name="sortOrder" label="Order"><InputNumber min={0} max={9999} precision={0} /></Form.Item>
    </>
  );
}

function CategoryForm({ category, options, editable, onSaved }: CategoryFormProps) {
  const [form] = Form.useForm<CategoryInput>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(category ?? NEW_CATEGORY), [form, category]);
  const save = (values: CategoryInput, keepOpen = false) => {
    const work = () => (category ? inventoryService.updateCategory(category, toInput(values)) : inventoryService.createCategory(toInput(values)));
    void run(work, { success: 'Category saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved(r, keepOpen));
  };
  const saveFirst = () => void form.validateFields().then((values) => save(values, true), () => undefined);
  return (
    <div className="flex flex-col gap-6">
      <Form form={form} layout="vertical" onFinish={(values) => save(values)} disabled={!editable || busy}>
        <CategoryFields form={form} category={category} options={options} />
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
      <MasterImages ownerType={CATEGORY_IMAGES} ownerId={category?.id} what="category" editable={editable} busy={busy} onSaveFirst={saveFirst} />
    </div>
  );
}

/** Create or edit an item category with its pricing defaults and HSN / SAC code (InventoryMasters.md §1.3). */
export function CategoryDrawer({ category: opened, options, onClose, onChanged, onRefresh }: CategoryDrawerProps) {
  const size = useDrawerSize(720);
  const [created, setCreated] = useState<Category | null>(null);
  const category = created ?? opened;
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  const saved = (result: Category, keepOpen: boolean) => {
    if (!keepOpen) { onChanged(); return; }
    setCreated(result);
    onRefresh();
  };
  const status = category && editable
    ? <StatusButton<Category> item={category} consequence="Documents can no longer choose it; active designs must be moved first." change={inventoryService.setCategoryStatus} onChanged={onChanged} />
    : null;
  return (
    <Drawer open title={category ? `${category.code} ${category.name}` : 'New item category'} onClose={onClose} size={size} destroyOnHidden extra={status}>
      <CategoryForm category={category} options={options} editable={editable} onSaved={saved} />
    </Drawer>
  );
}
