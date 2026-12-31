import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, InputNumber, Select } from 'antd';
import type { OldGoldReturnLot, OldGoldReturnPreviewLine } from '../../../models/oldGoldReturnModels';
import { formatWeight } from '../../../models/salesModels';

const lotLabel = (l: OldGoldReturnLot) =>
  `${l.lotNo} · ${l.categoryCode ?? ''} ${l.purityCode ?? ''} ${l.purityPercent}% · ${formatWeight(l.openGrossWeight)} g (fine ${formatWeight(l.openFineWeight)} g)`;

interface LotsProps {
  readonly lots: readonly OldGoldReturnLot[];
  readonly figures: readonly OldGoldReturnPreviewLine[];
}

/** One lot line: the lot (open lots of the branch only, not at a karigar, in transit or melting), its weight and the server's fine. */
function LotRow({ name, lots, fine, onRemove }: { readonly name: number; readonly lots: readonly OldGoldReturnLot[]; readonly fine: number | undefined; readonly onRemove: () => void }) {
  return (
    <div className="grid grid-cols-[1fr_160px_120px_40px] items-start gap-3">
      <Form.Item name={[name, 'lotId']} rules={[{ required: true, message: 'Choose the lot.' }]}>
        <Select showSearch optionFilterProp="label" options={lots.map((l) => ({ value: l.id, label: lotLabel(l) }))} notFoundContent="No open lot of this metal at the branch." />
      </Form.Item>
      <Form.Item name={[name, 'grossWeight']} rules={[{ required: true, message: 'Enter the weight.' }]}>
        <InputNumber min={0.001} precision={3} step={0.001} className="w-full" placeholder="Weight (g)" />
      </Form.Item>
      <div className="pt-1 tabular-nums text-ink-muted">{fine === undefined ? '—' : `fine ${formatWeight(fine)} g`}</div>
      <Button icon={<DeleteOutlined />} aria-label="Remove lot" onClick={onRemove} />
    </div>
  );
}

/** Gold: the lots given back; their fine (server) must equal the fine weight returned. */
export function ReturnLots({ lots, figures }: LotsProps) {
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-1">
          <div className="font-medium">Lots given back</div>
          {fields.map((f, i) => <LotRow key={f.key} name={f.name} lots={lots} fine={figures[i]?.fineWeight} onRemove={() => remove(f.name)} />)}
          <Button icon={<PlusOutlined />} onClick={() => add({})} className="self-start">Add lot</Button>
        </div>
      )}
    </Form.List>
  );
}
