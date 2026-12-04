import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, Select, Typography } from 'antd';
import { IconAction } from '@/shared/components/IconAction';
import { useAddressTypes } from '../hooks/useOrganizationData';
import { AddressLimits, type AddressInput, type AddressType } from '../models/organizationModels';

const COUNTRY_PATTERN = /^[A-Za-z]{2}$/;

interface AddressEntryProps {
  readonly name: number;
  readonly types: readonly AddressType[];
  /** Type codes used by the other entries (one address per type). */
  readonly takenTypes: readonly string[];
  readonly onRemove: () => void;
}

/** Type and the fields of one address: line 1 required, the rest optional; country as a two-letter ISO code. */
function AddressEntry({ name, types, takenTypes, onRemove }: AddressEntryProps) {
  const options = types.map((t) => ({ value: t.code, label: t.name, disabled: takenTypes.includes(t.code) }));
  return (
    <div className="rounded-md border border-line p-3">
      <div className="flex items-start gap-2">
        <Form.Item name={[name, 'addressTypeCode']} label="Address type" className="flex-1" rules={[{ required: true, message: 'Choose the address type.' }]}>
          <Select options={options} />
        </Form.Item>
        <div style={{ paddingTop: 30 }}><IconAction title="Remove address" tone="danger" icon={<DeleteOutlined />} onClick={onRemove} /></div>
      </div>
      <Form.Item name={[name, 'line1']} label="Address line 1" rules={[{ required: true, whitespace: true, message: 'Enter address line 1.' }]}>
        <Input maxLength={AddressLimits.line} />
      </Form.Item>
      <Form.Item name={[name, 'line2']} label="Address line 2"><Input maxLength={AddressLimits.line} /></Form.Item>
      <div className="grid grid-cols-1 gap-x-3 sm:grid-cols-2">
        <Form.Item name={[name, 'city']} label="City"><Input maxLength={AddressLimits.city} /></Form.Item>
        <Form.Item name={[name, 'region']} label="State / region"><Input maxLength={AddressLimits.region} /></Form.Item>
        <Form.Item name={[name, 'postalCode']} label="Postal code"><Input maxLength={AddressLimits.postalCode} /></Form.Item>
        <Form.Item name={[name, 'countryCode']} label="Country (ISO code)" normalize={(v?: string) => v?.toUpperCase()}
          rules={[{ pattern: COUNTRY_PATTERN, message: 'Two letters, e.g. AE.' }]}>
          <Input maxLength={AddressLimits.countryCode} placeholder="e.g. AE" />
        </Form.Item>
      </div>
    </div>
  );
}

/**
 * The unit's addresses as a form list (`addresses`): one entry per address type, added and removed freely. The
 * address types come from the server's reusable `address_types` table.
 */
export function AddressListField() {
  const { state } = useAddressTypes();
  const types = state.data ?? [];
  const form = Form.useFormInstance();
  const current = (Form.useWatch('addresses', form) as AddressInput[] | undefined) ?? [];
  const typeAt = current.map((a) => a?.addressTypeCode ?? '');
  const used = typeAt.filter(Boolean);
  // Types chosen by the other entries; compared by position, so entries without a type yet keep the indexes aligned.
  const takenBy = (index: number) => typeAt.filter((code, i) => i !== index && code !== '');
  return (
    <Form.List name="addresses">
      {(fields, { add, remove }) => (
        <div className="mb-6 flex flex-col gap-3">
          <Typography.Text strong>Addresses</Typography.Text>
          {fields.length === 0 && <Typography.Text type="secondary">No address yet.</Typography.Text>}
          {fields.map((field, index) => (
            <AddressEntry key={field.key} name={field.name} types={types} onRemove={() => remove(field.name)}
              takenTypes={takenBy(index)} />
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add({ addressTypeCode: types.find((t) => !used.includes(t.code))?.code })}
            disabled={types.length === 0 || used.length >= types.length} style={{ alignSelf: 'flex-start' }}>
            Add address
          </Button>
        </div>
      )}
    </Form.List>
  );
}
