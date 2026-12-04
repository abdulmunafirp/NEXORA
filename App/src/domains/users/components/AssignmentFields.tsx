import { Form, Select } from 'antd';
import type { OrganizationUnit } from '@/domains/organizations/models/organizationModels';

interface AssignmentFieldsProps {
  readonly organizations: readonly OrganizationUnit[];
  /** Already assigned units that are no longer selectable (inactive) but must stay visible. */
  readonly extraOptions?: readonly { readonly id: string; readonly label: string }[];
}

/** Organisation assignment (active financial entities only) and the default organisation (UserManagement.md §1.2). */
export function AssignmentFields({ organizations, extraOptions = [] }: AssignmentFieldsProps) {
  const form = Form.useFormInstance();
  const selected = (Form.useWatch('organizationIds', form) as string[] | undefined) ?? [];
  const options = [
    ...organizations.map((o) => ({ value: o.id, label: `${o.code} – ${o.name}` })),
    ...extraOptions.filter((e) => !organizations.some((o) => o.id === e.id)).map((e) => ({ value: e.id, label: e.label })),
  ];
  return (
    <>
      <Form.Item name="organizationIds" label="Organisations" rules={[{ required: true, type: 'array', min: 1, message: 'Assign at least one organisation.' }]}>
        <Select mode="multiple" options={options} optionFilterProp="label" />
      </Form.Item>
      <Form.Item name="defaultOrganizationId" label="Default organisation" dependencies={['organizationIds']}
        rules={[{ required: true, message: 'Choose the default organisation.' }, { validator: (_, value: string) => (!value || selected.includes(value) ? Promise.resolve() : Promise.reject(new Error('The default must be one of the assigned organisations.'))) }]}>
        <Select options={options.filter((o) => selected.includes(o.value))} />
      </Form.Item>
    </>
  );
}
