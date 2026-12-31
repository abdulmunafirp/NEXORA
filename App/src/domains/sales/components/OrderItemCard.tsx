import { CameraOutlined, DeleteOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Select, Typography } from 'antd';
import type { FormInstance } from 'antd';
import { OwnerAttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { ORDER_LINE_OWNER, type SalesCategoryOption, type SalesFormOptions } from '../models/salesModels';
import type { ItemForm, OrderForm } from './orderForm';
import { ReservationItem } from './ReservationItem';

interface ItemProps {
  readonly form: FormInstance<OrderForm>;
  readonly options: SalesFormOptions;
  readonly index: number;
}

const MAKING_LABELS: Readonly<Record<string, string>> = { PerGram: 'Making ₹/g', Fixed: 'Making ₹/piece', PercentOfMetal: 'Making % of metal' };

const useItem = (form: FormInstance<OrderForm>, index: number) => (Form.useWatch(['lines', index], form) as ItemForm | undefined) ?? {};

/** The category of the card fills in its karat, making charge and wastage (SO-R5). */
function chooseCategory(form: FormInstance<OrderForm>, index: number, category: SalesCategoryOption | undefined) {
  if (!category) return;
  form.setFieldValue(['lines', index, 'purityId'], category.purityId);
  form.setFieldValue(['lines', index, 'makingValue'], category.kind === 'Service' ? null : category.makingValue);
  form.setFieldValue(['lines', index, 'wastagePercent'], category.kind === 'Service' ? null : category.wastagePercent);
}

/** Description, category and karat (the karats of the category's metal). */
function ItemIdentity({ form, options, index }: ItemProps) {
  const item = useItem(form, index);
  const repair = Form.useWatch('orderType', form) === 'Repair';
  const category = options.categories.find((c) => c.id === item.categoryId);
  const categories = options.categories.filter((c) => (repair ? c.kind === 'Service' : c.kind !== 'Service'));
  const purities = options.purities.filter((p) => !category?.metalId || p.metalId === category.metalId);
  return (
    <>
      <Form.Item name={[index, 'description']} label="Description" rules={[{ required: true, message: 'Describe the item.' }]} className="md:col-span-2">
        <Input maxLength={200} placeholder={repair ? 'e.g. Resize ring, polish' : 'e.g. Bridal temple necklace'} />
      </Form.Item>
      <Form.Item name={[index, 'categoryId']} label="Category" rules={[{ required: true, message: 'Choose the category.' }]}>
        <Select showSearch optionFilterProp="label" onChange={(id: string) => chooseCategory(form, index, options.categories.find((c) => c.id === id))}
          options={categories.map((c) => ({ value: c.id, label: categoryPath(c) }))} />
      </Form.Item>
      {!repair && (
        <Form.Item name={[index, 'purityId']} label="Karat" rules={[{ required: true, message: 'Choose the karat.' }]}>
          <Select options={purities.map((p) => ({ value: p.id, label: p.code }))} />
        </Form.Item>
      )}
    </>
  );
}

/** Weights, making and wastage; making and wastage differ from the category only with sales.order.override-pricing. */
function ItemWeights({ form, options, index }: ItemProps) {
  const item = useItem(form, index);
  const category = options.categories.find((c) => c.id === item.categoryId);
  const locked = !options.canOverridePricing;
  const hint = locked ? 'From the category (changing it needs sales.order.override-pricing).' : undefined;
  return (
    <>
      <Form.Item name={[index, 'estGrossWeight']} label="Est. gross wt (g)"><InputNumber min={0} step={0.001} precision={3} className="w-full" /></Form.Item>
      <Form.Item name={[index, 'estNetWeight']} label="Est. net wt (g)" rules={[{ required: true, message: 'Enter the net weight.' }]}>
        <InputNumber min={0} step={0.001} precision={3} className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'makingValue']} label={MAKING_LABELS[category?.makingBasis ?? 'PerGram']} tooltip={hint}>
        <InputNumber min={0} step={1} precision={2} disabled={locked} className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'wastagePercent']} label="Wastage %" tooltip={hint}>
        <InputNumber min={0} max={30} step={0.1} precision={2} disabled={locked} className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'stoneDetails']} label="Stone details" className="md:col-span-2"><Input maxLength={300} placeholder="e.g. 0.5 ct solitaire, VVS2 F" /></Form.Item>
      <Form.Item name={[index, 'estStoneValue']} label="Est. stone value ₹"><InputNumber min={0} step={100} precision={2} className="w-full" /></Form.Item>
      <Form.Item name={[index, 'designRef']} label="Design ref."><Input maxLength={40} placeholder="YOA-D-..." /></Form.Item>
    </>
  );
}

/** A repair: the service charge and the customer's piece (description, weight as text). */
function ItemRepair({ index }: { readonly index: number }) {
  return (
    <>
      <Form.Item name={[index, 'serviceCharge']} label="Service charge ₹" rules={[{ required: true, message: 'Enter the service charge.' }]}>
        <InputNumber min={0.01} step={50} precision={2} className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'customerPiece']} label="Customer's piece" className="md:col-span-3"><Input maxLength={300} placeholder="e.g. 22K ring, about 6.2 g" /></Form.Item>
    </>
  );
}

/** Design photo / sketch through the Document service (the saved line is the owner); on an unsaved item Upload saves the draft first. */
function ItemPhotos({ form, index, onSaveDraft }: Omit<ItemProps, 'options'> & { readonly onSaveDraft: () => void }) {
  const lineId = useItem(form, index).id;
  if (!lineId) {
    return (
      <div className="flex flex-col gap-1">
        <Typography.Text>Design photo / sketch</Typography.Text>
        <Button type="dashed" icon={<CameraOutlined />} onClick={onSaveDraft} className="w-60">Upload</Button>
        <Typography.Text type="secondary">The draft is saved first.</Typography.Text>
      </div>
    );
  }
  return <OwnerAttachmentsPanel ownerType={ORDER_LINE_OWNER} ownerId={lineId} title="Design photo / sketch" attachable removable />;
}

/** The fields of the card by order type: a piece in stock, a repair, or a piece to make. */
function ItemFields(props: ItemProps) {
  const type = Form.useWatch('orderType', props.form) as string | undefined;
  if (type === 'StockReservation') return <ReservationItem {...props} />;
  return (
    <>
      <ItemIdentity {...props} />
      {type === 'Repair' ? <ItemRepair index={props.index} /> : <ItemWeights {...props} />}
    </>
  );
}

/** One item card of the New order drawer (client screen). */
export function OrderItemCard(props: ItemProps & { readonly onRemove: () => void; readonly onSaveDraft: () => void }) {
  const reservation = Form.useWatch('orderType', props.form) === 'StockReservation';
  return (
    <div className="rounded-lg border border-line bg-canvas p-4">
      <div className="mb-2 flex items-center justify-between">
        <b>Item {props.index + 1}</b>
        <Button type="text" icon={<DeleteOutlined />} onClick={props.onRemove} aria-label={`Remove item ${props.index + 1}`} />
      </div>
      <div className="grid grid-cols-1 gap-x-3 md:grid-cols-4">
        <ItemFields form={props.form} options={props.options} index={props.index} />
      </div>
      {!reservation && <ItemPhotos form={props.form} index={props.index} onSaveDraft={props.onSaveDraft} />}
    </div>
  );
}
