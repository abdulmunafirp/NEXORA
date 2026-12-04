import { Button, Form, Input } from 'antd';
import type { OrganizationUnit } from '@/domains/organizations/models/organizationModels';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { USERNAME_PATTERN, UserLimits, type CreateUserValues, type UserDetail } from '../models/userModels';
import { userService } from '../services/userService';
import { AssignmentFields } from './AssignmentFields';
import { ProfileFields } from './ProfileFields';

interface CreateUserFormProps {
  readonly organizations: readonly OrganizationUnit[];
  readonly onCreated: (user: UserDetail) => void;
}

/**
 * New user (UserManagement.md §1.1). The Identity Service provisions the account from the event; a temporary password
 * is set afterwards on the Security tab.
 */
export function CreateUserForm({ organizations, onCreated }: CreateUserFormProps) {
  const [form] = Form.useForm<CreateUserValues>();
  const { run, busy } = useAction();
  const submit = (values: CreateUserValues) => void run(() => userService.create(values), {
    success: 'User created. Set a temporary password on the Security tab once the login is ready.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((user) => user && onCreated(user));

  return (
    <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
      <Form.Item name="username" label="Username" extra="Letters, digits, '.', '_' or '-'. Cannot be changed later."
        rules={[{ required: true, message: 'Enter a username.' }, { pattern: USERNAME_PATTERN, message: '3-100 characters: letters, digits, ".", "_" or "-".' }]}>
        <Input maxLength={UserLimits.username} autoComplete="off" />
      </Form.Item>
      <ProfileFields />
      <AssignmentFields organizations={organizations} />
      <Button type="primary" htmlType="submit" loading={busy}>Create user</Button>
    </Form>
  );
}
