import { Button, Form, Select } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import type { OrganizationUnit } from '@/domains/organizations/models/organizationModels';
import { saveErrorHandler } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import type { UserAssignmentValues, UserDetail, UserProfileValues } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';
import { userService } from '../services/userService';
import { AssignmentFields } from './AssignmentFields';
import { ProfileFields } from './ProfileFields';

interface UserTabProps {
  readonly user: UserDetail;
  /** Reload after a save (also after a concurrency conflict, so the user sees the latest version). */
  readonly onChanged: () => void;
}

type ProfileFormValues = UserProfileValues & { readonly defaultOrganizationId: string };

/** Email, names, phone and default organisation. */
export function UserProfileTab({ user, onChanged }: UserTabProps) {
  const [form] = Form.useForm<ProfileFormValues>();
  const { run, busy } = useAction();
  const canEdit = usePermissions().has(UserPermissions.edit);
  useEffect(() => form.setFieldsValue({ ...user, defaultOrganizationId: user.defaultOrganizationId ?? '' }), [form, user]);
  const submit = ({ defaultOrganizationId, ...profile }: ProfileFormValues) => void run(() => userService.update(user, profile, defaultOrganizationId), {
    success: 'User saved.',
    onError: saveErrorHandler(form, onChanged),
  }).then((saved) => saved && onChanged());

  return (
    <Form form={form} layout="vertical" onFinish={submit} disabled={busy || !canEdit}>
      <ProfileFields />
      <Form.Item name="defaultOrganizationId" label="Default organisation" rules={[{ required: true }]}>
        <Select options={user.organizations.map((o) => ({ value: o.organizationId, label: `${o.code} – ${o.name}` }))} />
      </Form.Item>
      {canEdit && <Button type="primary" htmlType="submit" loading={busy}>Save changes</Button>}
    </Form>
  );
}

/** Replaces the organisation assignments and the default (UserManagement.md §1.2). */
export function UserOrganizationsTab({ user, onChanged, organizations }: UserTabProps & { readonly organizations: readonly OrganizationUnit[] }) {
  const [form] = Form.useForm<UserAssignmentValues>();
  const { run, busy } = useAction();
  const canEdit = usePermissions().has(UserPermissions.edit);
  useEffect(() => form.setFieldsValue({ organizationIds: user.organizations.map((o) => o.organizationId), defaultOrganizationId: user.defaultOrganizationId ?? '' }), [form, user]);
  const current = user.organizations.map((o) => ({ id: o.organizationId, label: `${o.code} – ${o.name} (${o.active ? 'active' : 'inactive'})` }));
  const submit = (values: UserAssignmentValues) => void run(() => userService.replaceOrganizations(user, values), {
    success: 'Organisation assignments saved.',
    onError: saveErrorHandler(form, onChanged),
  }).then((saved) => saved && onChanged());

  return (
    <Form form={form} layout="vertical" onFinish={submit} disabled={busy || !canEdit}>
      <AssignmentFields organizations={organizations} extraOptions={current} />
      {canEdit && <Button type="primary" htmlType="submit" loading={busy}>Save assignments</Button>}
    </Form>
  );
}
