import { Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance } from 'antd';
import type { LineDirection, LineKind, StockFormOptions, StockLot } from '../../models/stockModels';
import { toOptions } from './stockDocumentInput';

/** The masters a line may choose from (the branch's active ones) and the branch's open lots. */
export interface LineChoices {
  readonly options: StockFormOptions;
  readonly lots: readonly StockLot[];
}

export interface LineForm {
  readonly direction: LineDirection;
  readonly kind?: LineKind | null;
  readonly tagNo?: string | null;
  readonly lotId?: string | null;
  readonly categoryId?: string | null;
  readonly purityId?: string | null;
  readonly description?: string | null;
  readonly stoneDetails?: string | null;
  readonly purityPercent?: number | null;
  readonly grossWeight?: number | null;
  readonly stoneWeight?: number | null;
  readonly huid?: string | null;
  readonly costMetal?: number | null;
  readonly costMaking?: number | null;
  readonly costStone?: number | null;
  readonly costHallmark?: number | null;
  readonly costValue?: number | null;
  readonly locationId?: string | null;
}

const weight = { min: 0, step: 0.001, precision: 3, addonAfter: 'g', style: { width: 150 } } as const;
const money = { min: 0, step: 1, precision: 2, style: { width: 150 } } as const;
const required = (message: string) => [{ required: true, message }];

/** Out line: a piece by its tag no. (scanner) or weight from an open lot of the branch. */
export function IssueFields({ name, choices }: { readonly name: number; readonly choices: LineChoices }) {
  const lots = choices.lots.map((l) => ({ value: l.id, label: `${l.lotNo} · ${l.categoryCode} ${l.purityCode}` }));
  return (
    <>
      <Form.Item name={[name, 'tagNo']} label="Tag no."><Input placeholder="Scan a tag" maxLength={30} style={{ width: 200 }} /></Form.Item>
      <Form.Item name={[name, 'lotId']} label="or lot"><Select allowClear showSearch optionFilterProp="label" options={lots} style={{ width: 260 }} /></Form.Item>
      <Form.Item name={[name, 'grossWeight']} label="Lot weight"><InputNumber {...weight} /></Form.Item>
    </>
  );
}

/** In line creating a piece (has a description) or a lot (no description) of a Jewellery / Metal category. */
export function NewItemFields({ name, choices, form, path }: { readonly name: number; readonly choices: LineChoices; readonly form: FormInstance; readonly path: (string | number)[] }) {
  const kind = Form.useWatch<LineKind | undefined>([...path, name, 'kind'], form);
  const categoryId = Form.useWatch<string | undefined>([...path, name, 'categoryId'], form);
  const metalId = choices.options.categories.find((c) => c.id === categoryId)?.parentId;
  const categories = choices.options.categories.filter((c) => c.kind === 'Jewellery' || c.kind === 'Metal');
  return (
    <>
      <Form.Item name={[name, 'kind']} label="Item" initialValue="Piece"><Select options={[{ value: 'Piece', label: 'Tagged piece' }, { value: 'Lot', label: 'Lot' }]} style={{ width: 130 }} /></Form.Item>
      <Form.Item name={[name, 'categoryId']} label="Category" rules={required('Choose the category.')}><Select showSearch optionFilterProp="label" options={toOptions(categories)} style={{ width: 220 }} /></Form.Item>
      <Form.Item name={[name, 'purityId']} label="Karat"><Select allowClear options={toOptions(choices.options.purities.filter((p) => p.parentId === metalId))} style={{ width: 150 }} placeholder="Category default" /></Form.Item>
      {kind !== 'Lot' && <Form.Item name={[name, 'description']} label="Description" rules={required('Describe the piece.')}><Input maxLength={200} style={{ width: 240 }} /></Form.Item>}
      <Form.Item name={[name, 'grossWeight']} label="Gross" rules={required('Enter the gross weight.')}><InputNumber {...weight} /></Form.Item>
      {kind !== 'Lot' && <PieceExtras name={name} />}
    </>
  );
}

function PieceExtras({ name }: { readonly name: number }) {
  return (
    <>
      <Form.Item name={[name, 'stoneWeight']} label="Stone"><InputNumber {...weight} /></Form.Item>
      <Form.Item name={[name, 'stoneDetails']} label="Stone details"><Input maxLength={200} style={{ width: 200 }} /></Form.Item>
      <Form.Item name={[name, 'huid']} label="HUID" rules={[{ pattern: /^[A-Za-z0-9]{6}$/, message: '6 letters or digits.' }]}><Input maxLength={6} style={{ width: 100 }} /></Form.Item>
    </>
  );
}

/** Cost of a new item: metal, making, stone and hallmark for a piece; one value for a lot (only with inventory.cost.view). */
export function CostFields({ name, kind }: { readonly name: number; readonly kind: LineKind | undefined }) {
  if (kind === 'Lot') return <Form.Item name={[name, 'costValue']} label="Cost"><InputNumber {...money} /></Form.Item>;
  return (
    <>
      <Form.Item name={[name, 'costMetal']} label="Metal cost"><InputNumber {...money} /></Form.Item>
      <Form.Item name={[name, 'costMaking']} label="Making"><InputNumber {...money} /></Form.Item>
      <Form.Item name={[name, 'costStone']} label="Stones"><InputNumber {...money} /></Form.Item>
      <Form.Item name={[name, 'costHallmark']} label="Hallmark"><InputNumber {...money} /></Form.Item>
    </>
  );
}

/** Line of a tagging: one piece cut from the document's source lot (cost share computed by the server). */
export function TaggingFields({ name }: { readonly name: number }) {
  return (
    <>
      <Form.Item name={[name, 'description']} label="Description" rules={required('Describe the piece.')}><Input maxLength={200} style={{ width: 240 }} /></Form.Item>
      <Form.Item name={[name, 'grossWeight']} label="Gross" rules={required('Enter the gross weight.')}><InputNumber {...weight} /></Form.Item>
      <PieceExtras name={name} />
      <Form.Item name={[name, 'costStone']} label="Stone cost"><InputNumber {...money} /></Form.Item>
      <Form.Item name={[name, 'costHallmark']} label="Hallmark"><InputNumber {...money} /></Form.Item>
    </>
  );
}
