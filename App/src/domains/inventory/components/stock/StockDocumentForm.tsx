import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, DatePicker, Form, Input, Select } from 'antd';
import type { FormInstance } from 'antd';
import type { UnitOption } from '../../models/inventoryModels';
import type { StockDocumentConfig } from './documentTypes';
import { lineDirection, lineShape, locationOptions, type DocumentForm, type LineChoice } from './stockDocumentInput';
import { CostFields, IssueFields, NewItemFields, TaggingFields, type LineChoices } from './StockLineFields';


const CHOICES = [{ value: 'Out', label: 'Out' }, { value: 'In', label: 'In (new item)' }, { value: 'InLot', label: 'In (to a lot)' }];
const MELT_CHOICES = [{ value: 'Out', label: 'Input (melted)' }, { value: 'In', label: 'Output lot' }];
const PICKS: Partial<Record<string, typeof CHOICES>> = { adjustment: CHOICES, melt: MELT_CHOICES };

interface LineRowProps {
  readonly name: number;
  readonly config: StockDocumentConfig;
  readonly choices: LineChoices;
  readonly form: FormInstance<DocumentForm>;
  readonly onRemove: () => void;
}

/** One line of the grid; its fields follow the document type and the line's direction. */
function LineRow({ name, config, choices, form, onRemove }: LineRowProps) {
  const choice = Form.useWatch<LineChoice | undefined>(['lines', name, 'choice'], form);
  const kind = Form.useWatch(['lines', name, 'kind'], form);
  const mode = config.lineMode;
  const direction = lineDirection(choice, undefined, mode);
  const shape = choice === 'InLot' ? 'issue' : lineShape(mode, direction);
  const pick = PICKS[mode] ?? null;
  return (
    <div className="flex flex-wrap items-end gap-x-3 rounded border border-line p-3">
      {pick && <Form.Item name={[name, 'choice']} label="Line" initialValue="Out"><Select options={pick} style={{ width: 150 }} /></Form.Item>}
      {shape === 'issue' && <IssueFields name={name} choices={choices} />}
      {shape === 'new' && <NewItemFields name={name} choices={choices} form={form} path={['lines']} />}
      {shape === 'new' && mode === 'melt' && <Form.Item name={[name, 'purityPercent']} label="Measured %"><Input type="number" style={{ width: 110 }} /></Form.Item>}
      {shape === 'tagging' && <TaggingFields name={name} />}
      {shape === 'new' && mode !== 'melt' && choices.options.canSeeCost && <CostFields name={name} kind={kind ?? undefined} />}
      {shape !== 'issue' && <Form.Item name={[name, 'locationId']} label="Location"><Select allowClear options={locationOptions(choices.options)} style={{ width: 200 }} /></Form.Item>}
      <Button type="text" danger icon={<DeleteOutlined />} onClick={onRemove} aria-label="Remove line" />
    </div>
  );
}

/** Branch, date and the type's own header fields. */
function HeaderFields({ config, units, choices, locked }: { readonly config: StockDocumentConfig; readonly units: readonly UnitOption[]; readonly choices: LineChoices | null; readonly locked: boolean }) {
  const unitOptions = units.filter((u) => u.active).map((u) => ({ value: u.id, label: `${u.code} — ${u.name}` }));
  const anyLocation = (choices?.options.locations ?? []).filter((l) => l.kind !== 'Karigar' && l.kind !== 'InTransit').map((l) => ({ value: l.id, label: `${l.code} — ${l.name}` }));
  const untagged = (choices?.lots ?? []).filter((l) => l.valuation === 'Specific').map((l) => ({ value: l.id, label: `${l.lotNo} · ${l.categoryCode} ${l.purityCode} · ${l.openGrossWeight} g` }));
  return (
    <div className="flex flex-wrap gap-x-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}><Select options={unitOptions} disabled={locked} style={{ width: 240 }} /></Form.Item>
      <Form.Item name="documentDate" label="Date"><DatePicker placeholder="Today" /></Form.Item>
      {config.lineMode === 'transfer' && <Form.Item name="targetLocationId" label="To location" rules={[{ required: true, message: 'Choose where the stock goes.' }]}><Select showSearch optionFilterProp="label" options={anyLocation} style={{ width: 260 }} /></Form.Item>}
      {config.lineMode === 'tagging' && <Form.Item name="sourceLotId" label="Untagged lot" rules={[{ required: true, message: 'Choose the lot.' }]}><Select options={untagged} style={{ width: 300 }} /></Form.Item>}
      {config.lineMode === 'count' && <Form.Item name="sourceLocationId" label="Location counted" rules={[{ required: true, message: 'Choose the location.' }]}><Select options={choices ? locationOptions(choices.options) : []} style={{ width: 260 }} /></Form.Item>}
      <Form.Item name="reason" label="Reason" rules={config.reasonRequired ? [{ required: true, whitespace: true, message: 'Give the reason.' }] : []}><Input maxLength={500} style={{ width: 300 }} /></Form.Item>
      <Form.Item name="note" label="Note"><Input maxLength={500} style={{ width: 300 }} /></Form.Item>
    </div>
  );
}

interface DocumentFieldsProps {
  readonly config: StockDocumentConfig;
  readonly units: readonly UnitOption[];
  readonly choices: LineChoices | null;
  readonly form: FormInstance<DocumentForm>;
  readonly locked: boolean;
}

/** Header and line grid of a draft (no lines for a count: it is filled by scanning). */
export function DocumentFields({ config, units, choices, form, locked }: DocumentFieldsProps) {
  return (
    <>
      <HeaderFields config={config} units={units} choices={choices} locked={locked} />
      {config.lineMode !== 'count' && choices && (
        <Form.List name="lines">
          {(fields, { add, remove }) => (
            <div className="flex flex-col gap-2">
              {fields.map((f) => <LineRow key={f.key} name={f.name} config={config} choices={choices} form={form} onRemove={() => remove(f.name)} />)}
              <Button icon={<PlusOutlined />} onClick={() => add({})} className="self-start">Add line</Button>
            </div>
          )}
        </Form.List>
      )}
    </>
  );
}
