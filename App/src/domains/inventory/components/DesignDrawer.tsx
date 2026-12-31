import { App, Button, Drawer, Form, Input, InputNumber, Select, type FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { DESIGN_IMAGES, InventoryLimits, InventoryPermissions, type Category, type Design, type DesignInput } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';
import { StatusButton } from './InventoryList';
import { MasterImages } from './MasterImages';

interface DesignDrawerProps {
  /** The design to open, or null for a new one. */
  readonly design: Design | null;
  readonly categories: readonly Category[];
  readonly onClose: () => void;
  readonly onChanged: () => void;
  /** Reloads the list while the drawer stays open. */
  readonly onRefresh: () => void;
}

const blankToNull = (value: number | null | undefined) => (value === undefined ? null : value);

function toInput(values: DesignInput): DesignInput {
  return {
    ...values, code: values.code?.trim() || null, name: values.name.trim(), notes: values.notes?.trim() || null,
    estNetWeightMin: blankToNull(values.estNetWeightMin), estNetWeightMax: blankToNull(values.estNetWeightMax),
    makingValue: blankToNull(values.makingValue), wastagePercent: blankToNull(values.wastagePercent),
  };
}

/** Designs belong to an active jewellery category. */
const jewelleryCategories = (categories: readonly Category[], current: string | undefined) => categories.filter((c) => c.kind === 'Jewellery' && (c.active || c.id === current));

/** The main categories that have one of the categories, in their order. */
const mainOptions = (categories: readonly Category[]) =>
  [...new Map(categories.flatMap((c) => (c.mainCategoryId ? [[c.mainCategoryId, c.mainCategoryName ?? ''] as const] : [])))].map(([value, label]) => ({ value, label }));

/** Main category, then its subcategory. The main category only narrows the list; the design keeps the subcategory. */
function CategoryChoice({ form, categories, current }: { readonly form: FormInstance<DesignInput>; readonly categories: readonly Category[]; readonly current: string | undefined }) {
  const choices = jewelleryCategories(categories, current);
  const [mainId, setMainId] = useState(() => choices.find((c) => c.id === current)?.mainCategoryId ?? undefined);
  const mains = mainOptions(choices);
  const shown = mainId ? choices.filter((c) => c.mainCategoryId === mainId) : choices;
  const chooseMain = (id: string | undefined) => {
    setMainId(id);
    if (id && choices.find((c) => c.id === form.getFieldValue('categoryId'))?.mainCategoryId !== id) form.setFieldValue('categoryId', undefined);
  };
  return (
    <div className={mains.length > 0 ? 'grid gap-x-4 sm:grid-cols-2' : ''}>
      {mains.length > 0 && <Form.Item label="Main category"><Select<string> allowClear value={mainId ?? null} options={mains} onChange={chooseMain} placeholder="All" aria-label="Main category" /></Form.Item>}
      <Form.Item name="categoryId" label={mains.length > 0 ? 'Subcategory' : 'Category'} rules={[{ required: true, message: 'Choose a jewellery category.' }]}>
        <Select showSearch optionFilterProp="label" options={shown.map((c) => ({ value: c.id, label: mainId ? c.name : categoryPath(c) }))} notFoundContent="No active jewellery category"
          onChange={(id: string) => setMainId(choices.find((c) => c.id === id)?.mainCategoryId ?? undefined)} />
      </Form.Item>
    </div>
  );
}

function WeightAndPricing() {
  const number = (name: keyof DesignInput, label: string, max?: number) => (
    <Form.Item name={name} label={label} rules={[{ type: 'number', min: 0, ...(max ? { max } : {}), message: max ? `Between 0 and ${max}.` : 'Zero or more.' }]}>
      <InputNumber min={0} {...(max ? { max } : {})} precision={3} className="w-full" />
    </Form.Item>
  );
  return (
    <div className="grid gap-x-4 sm:grid-cols-2">
      {number('estNetWeightMin', 'Est. net weight from (g)')}
      {number('estNetWeightMax', 'Est. net weight to (g)')}
      {number('makingValue', 'Making override')}
      {number('wastagePercent', 'Wastage % override', 100)}
    </div>
  );
}

interface DesignFormProps {
  readonly design: Design | null;
  readonly categories: readonly Category[];
  readonly editable: boolean;
  /** `keepOpen`: saved only to add images to it. */
  readonly onSaved: (saved: Design, keepOpen: boolean) => void;
}

function DesignFields({ form, design, categories }: Pick<DesignFormProps, 'design' | 'categories'> & { readonly form: FormInstance<DesignInput> }) {
  return (
    <>
      <Form.Item name="code" label="Code" extra={design ? undefined : 'Leave empty to number it automatically (setting numbering.design.format).'}><Input maxLength={InventoryLimits.code} placeholder={design ? undefined : 'Generated on save'} /></Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={InventoryLimits.name} /></Form.Item>
      <CategoryChoice form={form} categories={categories} current={design?.categoryId} />
      <WeightAndPricing />
      <Form.Item name="notes" label="Notes"><Input.TextArea maxLength={InventoryLimits.designNotes} rows={3} /></Form.Item>
    </>
  );
}

function DesignForm({ design, categories, editable, onSaved }: DesignFormProps) {
  const [form] = Form.useForm<DesignInput>();
  const { run, busy } = useAction();
  const { message } = App.useApp();
  useEffect(() => form.setFieldsValue(design ?? {}), [form, design]);
  const save = (values: DesignInput, keepOpen = false) => {
    const work = () => (design ? inventoryService.updateDesign(design, toInput(values)) : inventoryService.createDesign(toInput(values)));
    void run(work, { onError: (e) => applyFieldErrors(form, e) }).then((r) => { if (r) { void message.success(`Design ${r.code} saved.`); onSaved(r, keepOpen); } });
  };
  const saveFirst = () => void form.validateFields().then((values) => save(values, true), () => undefined);
  return (
    <div className="flex flex-col gap-6">
      <Form form={form} layout="vertical" onFinish={(values) => save(values)} disabled={!editable || busy}>
        <DesignFields form={form} design={design} categories={categories} />
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
      <MasterImages ownerType={DESIGN_IMAGES} ownerId={design?.id} what="design" editable={editable} busy={busy} onSaveFirst={saveFirst} />
    </div>
  );
}

/** Create or edit a design (InventoryMasters.md §1.4). Overrides left empty use the category's defaults. */
export function DesignDrawer({ design: opened, categories, onClose, onChanged, onRefresh }: DesignDrawerProps) {
  const size = useDrawerSize(640);
  const [created, setCreated] = useState<Design | null>(null);
  const design = created ?? opened;
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  const saved = (result: Design, keepOpen: boolean) => {
    if (!keepOpen) { onChanged(); return; }
    setCreated(result);
    onRefresh();
  };
  const status = design && editable
    ? <StatusButton<Design> item={design} consequence="New stock and orders can no longer choose it." change={inventoryService.setDesignStatus} onChanged={onChanged} /> : null;
  return (
    <Drawer open title={design ? `${design.code} ${design.name}` : 'New design'} onClose={onClose} size={size} destroyOnHidden extra={status}>
      <DesignForm design={design} categories={categories} editable={editable} onSaved={saved} />
    </Drawer>
  );
}
