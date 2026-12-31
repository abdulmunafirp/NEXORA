import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Select, Tooltip } from 'antd';
import type { FormInstance } from 'antd';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import type { PreviewState } from '../hooks/useBillPreview';
import { formatWeight, isStockKind, type BillFormOptions, type BillPreviewLine, type CategoryOption } from '../models/purchasingModels';
import { categoryDefaults, type BillForm, type LineForm } from './billInput';

const weight = { min: 0, step: 0.001, precision: 3, addonAfter: 'g', style: { width: 140 } } as const;
const required = (message: string) => [{ required: true, message }];

/** A figure the server computed (fine and net weight, tax); '—' until the preview answers. */
function Computed({ label, value }: { readonly label: string; readonly value: string }) {
  return (
    <div className="flex flex-col pb-6" style={{ minWidth: 110 }}>
      <span className="text-xs text-ink-muted">{label}</span>
      <span className="tabular-nums leading-8">{value}</span>
    </div>
  );
}

interface RowProps {
  readonly name: number;
  readonly form: FormInstance<BillForm>;
  readonly options: BillFormOptions;
  readonly computed: BillPreviewLine | undefined;
  readonly onRemove: () => void;
}

/** Category, description and amount of every line; on change of category its purity, purity % and description are proposed. */
function CommonFields({ name, form, options }: Omit<RowProps, 'computed' | 'onRemove'>) {
  const categories = options.categories.map((c) => ({ value: c.id, label: `${c.code} — ${categoryPath(c)}` }));
  const choose = (id: string) => {
    const defaults = categoryDefaults(options.categories.find((c) => c.id === id));
    const current = form.getFieldValue(['lines', name]) as LineForm | undefined;
    form.setFieldValue(['lines', name], { ...current, ...defaults, description: current?.description || defaults.description, categoryId: id });
  };
  return (
    <>
      <Form.Item name={[name, 'description']} label="Description"><Input maxLength={200} style={{ width: 220 }} /></Form.Item>
      <Form.Item name={[name, 'categoryId']} label="Category" rules={required('Choose the category.')}>
        <Select showSearch optionFilterProp="label" options={categories} onChange={choose} style={{ width: 220 }} />
      </Form.Item>
    </>
  );
}

/** Gross, purity and purity % of a Metal / Jewellery line; Jewellery also stone weight and the computed net. */
function WeightFields({ name, form, options, kind, metalId, computed }: Omit<RowProps, 'onRemove'> & { readonly kind: CategoryOption['kind']; readonly metalId: string | null }) {
  const purities = options.purities.filter((p) => p.metalId === metalId).map((p) => ({ value: p.id, label: `${p.code} (${p.purityPercent} %)` }));
  const pickPurity = (id: string) => form.setFieldValue(['lines', name, 'purityPercent'], options.purities.find((p) => p.id === id)?.purityPercent ?? null);
  return (
    <>
      <Form.Item name={[name, 'grossWeight']} label="Gross g" rules={required('Enter the gross weight.')}><InputNumber {...weight} /></Form.Item>
      {kind === 'Jewellery' && <Form.Item name={[name, 'stoneWeight']} label="Stone g"><InputNumber {...weight} /></Form.Item>}
      {kind === 'Jewellery' && <Computed label="Net g" value={formatWeight(computed?.netWeight)} />}
      <Form.Item name={[name, 'purityId']} label="Purity"><Select options={purities} onChange={pickPurity} style={{ width: 130 }} /></Form.Item>
      <Form.Item name={[name, 'purityPercent']} label="Purity %"><InputNumber min={0.01} max={100} step={0.01} precision={4} style={{ width: 110 }} /></Form.Item>
      <Computed label="Fine g" value={formatWeight(computed?.fineWeight)} />
    </>
  );
}

/** Amount; stock lines may ask the server for fine × the basis board rate (the amount stays editable). */
function AmountField({ name, form, stock }: { readonly name: number; readonly form: FormInstance<BillForm>; readonly stock: boolean }) {
  const useRate = () => form.setFieldValue(['lines', name, 'useBoardRate'], true);
  return (
    <div className="flex items-end gap-1">
      <Form.Item name={[name, 'amount']} label="Amount ₹" rules={required('Enter the amount.')}><InputNumber min={0} step={1} precision={2} style={{ width: 150 }} /></Form.Item>
      {stock && <Form.Item label=" "><Tooltip title="Amount = fine weight × the board rate of the bill date"><Button onClick={useRate}>Use board rate</Button></Tooltip></Form.Item>}
    </div>
  );
}

/** One line of the grid; its fields follow the kind of its category (SupplierBills.md §1.3). */
function LineRow({ name, form, options, computed, onRemove }: RowProps) {
  const categoryId = Form.useWatch<string | undefined>(['lines', name, 'categoryId'], form);
  const category = options.categories.find((c) => c.id === categoryId);
  const stock = isStockKind(category?.kind);
  const tax = computed?.taxCode ? `${computed.taxCode}${computed.taxRatePercent !== null ? ` · ${computed.taxRatePercent} %` : ''}` : '—';
  return (
    <div className="flex flex-wrap items-end gap-x-3 rounded-lg border border-line p-3">
      <CommonFields name={name} form={form} options={options} />
      {stock && category && <WeightFields name={name} form={form} options={options} kind={category.kind} metalId={category.metalId} computed={computed} />}
      <AmountField name={name} form={form} stock={stock} />
      <Computed label="GST" value={tax} />
      <Form.Item label=" "><Button type="text" danger icon={<DeleteOutlined />} onClick={onRemove} aria-label="Remove line" /></Form.Item>
    </div>
  );
}

/** The line grid with "Add line"; computed figures come from the server preview of the whole bill. */
export function BillLineGrid({ form, options, preview }: { readonly form: FormInstance<BillForm>; readonly options: BillFormOptions; readonly preview: PreviewState }) {
  const computedOf = (row: number) => preview.preview?.lines[preview.indexes.indexOf(row)];
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((f) => <LineRow key={f.key} name={f.name} form={form} options={options} computed={computedOf(f.name)} onRemove={() => remove(f.name)} />)}
          <Button icon={<PlusOutlined />} onClick={() => add({})} className="self-start">Add line</Button>
        </div>
      )}
    </Form.List>
  );
}
