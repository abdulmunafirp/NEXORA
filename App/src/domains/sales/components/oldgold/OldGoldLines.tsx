import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance, FormListFieldData } from 'antd';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import type { OldGoldFormOptions, OldGoldPreviewLine } from '../../models/oldGoldModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import type { OldGoldForm } from './oldGoldForm';

interface RowProps {
  readonly form: FormInstance<OldGoldForm>;
  readonly field: FormListFieldData;
  readonly options: OldGoldFormOptions;
  readonly figures: OldGoldPreviewLine | undefined;
  readonly onRemove: (() => void) | null;
}

const MAX_DEDUCTION = 30;
const weightRule = { required: true, message: 'Enter the weight.' };

/** Purities of the category's metal; choosing a category takes its declared purity. */
function useCategoryPurities({ form, field, options }: Pick<RowProps, 'form' | 'field' | 'options'>) {
  const categoryId = Form.useWatch(['lines', field.name, 'categoryId'], form) as string | null | undefined;
  const metalId = options.categories.find((c) => c.id === categoryId)?.metalId;
  const purities = options.purities.filter((p) => p.metalId === metalId).map((p) => ({ value: p.id, label: `${p.code} (${p.purityPercent}%)` }));
  const onCategory = (id: string) => form.setFieldValue(['lines', field.name, 'purityId'], options.categories.find((c) => c.id === id)?.purityId ?? null);
  return { purities, onCategory };
}

/** The server's figures of the line: fine weight, the deduction and what is credited, and its value. */
function LineFigures({ figures: f }: { readonly figures: OldGoldPreviewLine | undefined }) {
  if (!f) return <div className="text-ink-muted">Figures follow once the line is complete.</div>;
  return (
    <div className="tabular-nums text-ink-muted">
      Net {formatWeight(f.netWeight)} g · fine {formatWeight(f.fineWeight)} g at {f.testedPurityPercent}% · less {f.deductionPercent}% →
      credited <b>{formatWeight(f.creditedFineWeight)} g</b> · value <b>{formatMoney(f.value)}</b>
    </div>
  );
}

/** Category, purity, description and pieces. */
function ItemFields({ form, field, options }: Pick<RowProps, 'form' | 'field' | 'options'>) {
  const { purities, onCategory } = useCategoryPurities({ form, field, options });
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-[1fr_1fr_2fr_90px]">
      <Form.Item name={[field.name, 'categoryId']} label="Category" rules={[{ required: true, message: 'Choose the category.' }]}>
        <Select showSearch optionFilterProp="label" onChange={onCategory} options={options.categories.map((c) => ({ value: c.id, label: `${categoryPath(c)} (${c.code})` }))} />
      </Form.Item>
      <Form.Item name={[field.name, 'purityId']} label="Declared purity"><Select allowClear options={purities} /></Form.Item>
      <Form.Item name={[field.name, 'description']} label="Description"><Input maxLength={200} placeholder="e.g. broken chain, two bangles" /></Form.Item>
      <Form.Item name={[field.name, 'pieces']} label="Pieces"><InputNumber min={1} max={9999} precision={0} className="w-full" /></Form.Item>
    </div>
  );
}

/** Gross and less weight (stones, wax, dirt), the tested purity and the deduction (lowered only with sales.oldgold.override). */
function MeasureFields({ field, options }: Pick<RowProps, 'field' | 'options'>) {
  const deduction = `${options.defaultDeductionPercent}% (default)`;
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-4">
      <Form.Item name={[field.name, 'grossWeight']} label="Gross weight (g)" rules={[weightRule]}><InputNumber min={0.001} precision={3} className="w-full" /></Form.Item>
      <Form.Item name={[field.name, 'lessWeight']} label="Less weight (g)"><InputNumber min={0} precision={3} className="w-full" /></Form.Item>
      <Form.Item name={[field.name, 'testedPurityPercent']} label="Tested purity %"><InputNumber min={0.0001} max={100} precision={4} className="w-full" placeholder="Declared %" /></Form.Item>
      <Form.Item name={[field.name, 'deductionPercent']} label="Deduction %">
        <InputNumber min={0} max={MAX_DEDUCTION} precision={2} className="w-full" placeholder={deduction} disabled={!options.canOverrideDeduction} />
      </Form.Item>
    </div>
  );
}

function LineRow({ form, field, options, figures, onRemove }: RowProps) {
  return (
    <div className="rounded-lg border border-line p-3">
      <div className="mb-2 flex items-center justify-between"><b>Line {field.name + 1}</b>
        {onRemove && <Button type="text" icon={<DeleteOutlined />} aria-label="Remove line" onClick={onRemove} />}</div>
      <ItemFields form={form} field={field} options={options} />
      <MeasureFields field={field} options={options} />
      <LineFigures figures={figures} />
    </div>
  );
}

/** The old gold received, one line per category and purity (OldGoldExchange.md §1.2), with the server's figures. */
export function OldGoldLines({ form, options, figures }: { readonly form: FormInstance<OldGoldForm>; readonly options: OldGoldFormOptions; readonly figures: readonly OldGoldPreviewLine[] }) {
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-3">
          {fields.map((field, index) => (
            <LineRow key={field.key} form={form} field={field} options={options} figures={figures.find((f) => f.lineNo === index + 1)}
              onRemove={fields.length > 1 ? () => remove(field.name) : null} />
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add({ pieces: 1, lessWeight: 0 })} disabled={fields.length >= 50} className="self-start">Add line</Button>
        </div>
      )}
    </Form.List>
  );
}
