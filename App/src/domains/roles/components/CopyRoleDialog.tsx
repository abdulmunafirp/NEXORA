import { Form, Modal } from 'antd';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import type { CopyRoleValues, Role } from '../models/roleModels';
import { roleService } from '../services/roleService';
import { RoleCodeField, RoleNameFields } from './RoleFields';

interface CopyRoleDialogProps {
  readonly role: Role;
  readonly onClose: () => void;
  readonly onCopied: (roleId: string) => void;
}

/** Creates a new role with the same permissions (RolePermissionManagement.md §1.3). */
export function CopyRoleDialog({ role, onClose, onCopied }: CopyRoleDialogProps) {
  const [form] = Form.useForm<CopyRoleValues>();
  const { run, busy } = useAction();
  const submit = (values: CopyRoleValues) => void run(() => roleService.copy(role, values), {
    success: `Role copied from ${role.code}.`,
    onError: (error) => applyFieldErrors(form, error),
  }).then((copy) => copy && onCopied(copy.id));

  return (
    <Modal open title={`Copy ${role.name}`} okText="Copy" onOk={() => form.submit()} onCancel={onClose} confirmLoading={busy} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy} preserve={false} initialValues={{ name: `${role.name} (copy)` }}>
        <RoleCodeField />
        <RoleNameFields withDescription={false} />
      </Form>
    </Modal>
  );
}
