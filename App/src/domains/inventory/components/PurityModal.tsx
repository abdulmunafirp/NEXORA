import { Checkbox, Form, Input, InputNumber, Modal, Select } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { InventoryLimits, RATE_MODES, type Metal, type Purity, type PurityInput } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

interface PurityModalProps {
  readonly metal: Metal;
  /** The purity to edit, or null for a new one. */
  readonly purity: Purity | null;
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

const DEFAULTS: Partial<PurityInput> = { rateMode: 'Derived', isRateBasis: false, sortOrder: 0 };

/** Create or edit a purity. The first purity of a metal must be its rate basis; the basis is never Manual (server rules). */
export function PurityModal({ metal, purity, onClose, onSaved }: PurityModalProps) {
  const [form] = Form.useForm<PurityInput>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(purity ?? { ...DEFAULTS, isRateBasis: metal.purities.length === 0 }), [form, purity, metal]);
  const save = (values: PurityInput) => {
    const input = { ...values, code: values.code.trim(), name: values.name.trim() };
    const work = () => (purity ? inventoryService.updatePurity(purity, input) : inventoryService.createPurity(metal.id, input));
    void run(work, { success: 'Purity saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  };
  return (
    <Modal open title={purity ? `${metal.code} ${purity.code}` : `New purity of ${metal.code}`} onCancel={onClose} onOk={() => form.submit()} okText="Save" confirmLoading={busy} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={save} disabled={busy}>
        <Form.Item name="code" label="Code" rules={[{ required: true, whitespace: true, message: 'Enter a code, e.g. 22K.' }]}><Input maxLength={InventoryLimits.code} /></Form.Item>
        <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={InventoryLimits.name} /></Form.Item>
        <Form.Item name="purityPercent" label="Purity %" rules={[{ required: true, type: 'number', min: 0.0001, max: 100, message: 'Between 0 and 100.' }]}
          extra={purity ? 'Locked once a board rate uses this purity: create a new purity instead.' : undefined}>
          <InputNumber min={0} max={100} precision={4} className="w-full" />
        </Form.Item>
        <Form.Item name="rateMode" label="Rate" rules={[{ required: true }]}><Select options={[...RATE_MODES]} /></Form.Item>
        <Form.Item name="isRateBasis" valuePropName="checked" extra="The basis rate is entered daily; derived purities follow it."><Checkbox>Rate basis of {metal.code}</Checkbox></Form.Item>
        <Form.Item name="sortOrder" label="Order"><InputNumber min={0} max={9999} precision={0} /></Form.Item>
      </Form>
    </Modal>
  );
}
