import { Alert, Button, Form, Space } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { saveErrorHandler } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import type { Role, RoleDetailsValues } from '../models/roleModels';
import { RolePermissions } from '../models/rolePermissions';
import { roleService } from '../services/roleService';
import { CopyRoleDialog } from './CopyRoleDialog';
import { RoleNameFields } from './RoleFields';

interface RoleTabProps {
  readonly role: Role;
  /** Reload after a change; with an id, open that role instead (after a copy). */
  readonly onChanged: (openId?: string) => void;
}

/**
 * Copy, shown with its permission. Deactivate / reactivate are row actions of the role list (next_step.md R1).
 */
function RoleActions({ role, onChanged }: RoleTabProps) {
  const { has } = usePermissions();
  const [copying, setCopying] = useState(false);
  if (!has(RolePermissions.create) || role.grantsAll) return null;
  return (
    <Space wrap>
      <Button onClick={() => setCopying(true)}>Copy</Button>
      {copying && <CopyRoleDialog role={role} onClose={() => setCopying(false)} onCopied={(id) => { setCopying(false); onChanged(id); }} />}
    </Space>
  );
}

/** Name and description (the code is immutable), plus the role actions. */
export function RoleDetailsTab({ role, onChanged }: RoleTabProps) {
  const [form] = Form.useForm<RoleDetailsValues>();
  const { run, busy } = useAction();
  const canEdit = usePermissions().has(RolePermissions.edit) && !role.isSystem;
  useEffect(() => form.setFieldsValue({ name: role.name, description: role.description ?? '' }), [form, role]);
  const save = (values: RoleDetailsValues) => void run(() => roleService.update(role, values), {
    success: 'Role saved.',
    onError: saveErrorHandler(form, () => onChanged()),
  }).then((saved) => saved && onChanged());

  return (
    <div className="flex flex-col gap-4">
      {role.isSystem && <Alert type="info" showIcon message="Protected system role. It holds every permission and cannot be changed, copied or deactivated." />}
      <RoleActions role={role} onChanged={onChanged} />
      <Form form={form} layout="vertical" onFinish={save} disabled={busy || !canEdit}>
        <RoleNameFields />
        {canEdit && <Button type="primary" htmlType="submit" loading={busy}>Save changes</Button>}
      </Form>
    </div>
  );
}
