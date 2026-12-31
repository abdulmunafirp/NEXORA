import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Checkbox, Form, Input, Typography } from 'antd';
import { PartyAddressList } from '@/domains/accounts/components/parties/PartyFormFields';
import { IconAction } from '@/shared/components/IconAction';
import { MOBILE_PATTERN, PartyMasterLimits, type AddressType, type PartyContact } from '../../models/partyMasterModels';
import { DisabledArea } from './DisabledArea';

/** At most one primary contact: marking one clears the mark on the others. */
function usePrimaryToggle() {
  const form = Form.useFormInstance();
  return (index: number, checked: boolean) => {
    if (!checked) return;
    const contacts = (form.getFieldValue('contacts') as Partial<PartyContact>[] | undefined) ?? [];
    form.setFieldValue('contacts', contacts.map((c, i) => ({ ...c, isPrimary: i === index })));
  };
}

/** Contact persons: name, role, mobile, email and the primary mark (PartyMaster.md §1.3, at most 10). */
function PartyContactList() {
  const togglePrimary = usePrimaryToggle();
  return (
    <Form.List name="contacts">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((field) => (
            <div key={field.key} className="grid grid-cols-1 gap-2 rounded border border-line p-2 md:grid-cols-2">
              <Form.Item name={[field.name, 'name']} rules={[{ required: true, whitespace: true, message: 'Enter the contact name.' }]} className="mb-0!"><Input placeholder="Name" maxLength={PartyMasterLimits.contactName} /></Form.Item>
              <Form.Item name={[field.name, 'role']} className="mb-0!"><Input placeholder="Role / designation" maxLength={PartyMasterLimits.contactRole} /></Form.Item>
              <Form.Item name={[field.name, 'mobile']} rules={[{ pattern: MOBILE_PATTERN, message: "Digits, '+' and spaces only." }]} className="mb-0!"><Input placeholder="Mobile" maxLength={PartyMasterLimits.mobile} /></Form.Item>
              <Form.Item name={[field.name, 'email']} rules={[{ type: 'email', message: 'Enter a valid email address.' }]} className="mb-0!"><Input placeholder="Email" maxLength={PartyMasterLimits.email} /></Form.Item>
              <Form.Item name={[field.name, 'isPrimary']} valuePropName="checked" className="mb-0!"><Checkbox onChange={(e) => togglePrimary(field.name, e.target.checked)}>Primary contact</Checkbox></Form.Item>
              <div className="flex justify-end"><IconAction title="Remove contact" tone="danger" icon={<DeleteOutlined />} onClick={() => remove(field.name)} /></div>
            </div>
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add({ isPrimary: fields.length === 0 })} disabled={fields.length >= PartyMasterLimits.maxContacts} className="self-start">Add contact</Button>
        </div>
      )}
    </Form.List>
  );
}

/** Addresses (one per type; registered and composition parties need a BILLING address) and contact persons. */
export function PartyAddressContactFields({ addressTypes, walkIn }: { readonly addressTypes: readonly AddressType[]; readonly walkIn: boolean }) {
  return (
    <DisabledArea disabled={walkIn ? true : undefined}>
      <div className="flex flex-col gap-4">
        <Typography.Title level={5} className="mb-0!">Addresses</Typography.Title>
        <PartyAddressList addressTypes={addressTypes} />
        <Typography.Title level={5} className="mb-0!">Contact persons</Typography.Title>
        <PartyContactList />
      </div>
    </DisabledArea>
  );
}
