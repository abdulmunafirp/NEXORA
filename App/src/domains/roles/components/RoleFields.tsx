import { Form, Input } from 'antd';
import { ROLE_CODE_PATTERN, RoleLimits } from '../models/roleModels';

const CODE_RULES = [
  { required: true, message: 'Enter a code.' },
  { pattern: ROLE_CODE_PATTERN, message: 'Start with a letter; use letters, digits, "-" or "_" (2-50 characters).' },
];

/** Role code (immutable after creation; stored as typed, unique ignoring letter case). */
export function RoleCodeField() {
  return (
    <Form.Item name="code" label="Code" rules={CODE_RULES}>
      <Input maxLength={RoleLimits.code} placeholder="e.g. AP_CLERK" />
    </Form.Item>
  );
}

/** Name (unique in any letter case) and optional description. */
export function RoleNameFields({ withDescription = true }: { readonly withDescription?: boolean }) {
  return (
    <>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}>
        <Input maxLength={RoleLimits.name} />
      </Form.Item>
      {withDescription && (
        <Form.Item name="description" label="Description">
          <Input.TextArea maxLength={RoleLimits.description} rows={3} showCount />
        </Form.Item>
      )}
    </>
  );
}
