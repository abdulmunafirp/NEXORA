import { Button, Form } from 'antd';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import type { CreateRoleValues } from '../models/roleModels';
import { roleService } from '../services/roleService';
import { RoleCodeField, RoleNameFields } from './RoleFields';

/** Creates an empty, active role; its permissions are set in the matrix afterwards. */
export function CreateRoleForm({ onCreated }: { readonly onCreated: (roleId: string) => void }) {
  const [form] = Form.useForm<CreateRoleValues>();
  const { run, busy } = useAction();
  const submit = (values: CreateRoleValues) => void run(() => roleService.create(values), {
    success: 'Role created. Choose its permissions next.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((role) => role && onCreated(role.id));

  return (
    <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
      <RoleCodeField />
      <RoleNameFields />
      <Button type="primary" htmlType="submit" loading={busy}>Create role</Button>
    </Form>
  );
}
