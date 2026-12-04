import { Alert, Button, Form, Select, Skeleton, Tag } from 'antd';
import { useEffect, useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useRoleOptions, useUserRoles } from '@/domains/roles/hooks/useRoleData';
import type { RoleSummary, UserRole } from '@/domains/roles/models/roleModels';
import { RolePermissions } from '@/domains/roles/models/rolePermissions';
import { userRoleService } from '@/domains/roles/services/roleService';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import type { UserDetail } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';

interface RoleAssignmentProps {
  readonly userId: string;
  readonly organizationId: string;
  readonly current: readonly UserRole[];
  readonly roles: readonly RoleSummary[];
  readonly editable: boolean;
  readonly onSaved: () => void;
}

/** Active roles can be granted; a held inactive role stays selectable so it can be kept or removed. */
function roleOptions(roles: readonly RoleSummary[], current: readonly UserRole[]) {
  const held = new Set(current.map((r) => r.roleId));
  return roles.filter((r) => r.active || held.has(r.id))
    .map((r) => ({ value: r.id, label: r.active ? `${r.name} (${r.code})` : `${r.name} (${r.code}, inactive)` }));
}

function RoleAssignment({ userId, organizationId, current, roles, editable, onSaved }: RoleAssignmentProps) {
  const [form] = Form.useForm<{ roleIds: string[] }>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue({ roleIds: current.map((r) => r.roleId) }), [form, current]);
  const save = ({ roleIds }: { roleIds: string[] }) => void run(() => userRoleService.replace(userId, organizationId, roleIds ?? []), {
    success: 'Roles saved. They apply on the user\'s next request.',
  }).then((saved) => saved && onSaved());

  if (!editable) {
    return current.length === 0 ? <Alert type="info" message="No roles in this organisation." /> : <div className="flex flex-wrap gap-2">{current.map((r) => <Tag key={r.roleId}>{r.roleName}</Tag>)}</div>;
  }
  return (
    <Form form={form} layout="vertical" onFinish={save} disabled={busy}>
      <Form.Item name="roleIds" label="Roles in this organisation">
        <Select mode="multiple" allowClear options={roleOptions(roles, current)} optionFilterProp="label" placeholder="No roles" />
      </Form.Item>
      <Button type="primary" htmlType="submit" loading={busy}>Save roles</Button>
    </Form>
  );
}

/** Roles of the user per assigned organisation (UserManagement.md §1.6, RolePermissionManagement.md §1.4). */
export function UserRolesTab({ user }: { readonly user: UserDetail }) {
  const { has } = usePermissions();
  const isSelf = useAuth().session?.claims.userId === user.id;
  const canViewRoles = has(RolePermissions.view);
  const editable = has(UserPermissions.assignRoles) && canViewRoles && !isSelf;
  const [organizationId, setOrganizationId] = useState(user.defaultOrganizationId ?? user.organizations[0]?.organizationId);
  const assigned = useUserRoles(user.id, organizationId);
  const roles = useRoleOptions(editable);
  if (assigned.state.phase === 'failed') return <LoadError error={assigned.state.error} onRetry={() => void assigned.reload()} />;
  if (roles.state.phase === 'failed') return <LoadError error={roles.state.error} onRetry={() => void roles.reload()} />;

  return (
    <div className="flex flex-col gap-4">
      {isSelf && <Alert type="info" showIcon message="You cannot change your own roles." />}
      <Select value={organizationId} onChange={setOrganizationId} options={user.organizations.map((o) => ({ value: o.organizationId, label: `${o.code} – ${o.name}` }))} />
      {!organizationId && <Alert type="info" message="The user has no organisation assignments." />}
      {organizationId && (assigned.state.phase !== 'loaded' || (editable && !roles.state.data)
        ? <Skeleton active />
        : <RoleAssignment userId={user.id} organizationId={organizationId} current={assigned.state.data} roles={roles.state.data ?? []} editable={editable} onSaved={() => void assigned.reload()} />)}
    </div>
  );
}
