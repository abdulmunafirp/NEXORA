import { Button, Descriptions, Form, Input, Tag } from 'antd';
import { useEffect } from 'react';
import { saveErrorHandler } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { ProfileLimits, type MyProfile, type MyProfileValues } from '../models/profileModels';
import { profileService } from '../services/profileService';

interface MyDetailsProps {
  readonly profile: MyProfile;
  /** Reload after a save (also after a concurrency conflict, so the latest version is shown). */
  readonly onChanged: () => void;
}

/** Read-only facts: changed by an administrator only. */
function AccountFacts({ profile }: { readonly profile: MyProfile }) {
  return (
    <Descriptions size="small" bordered column={1} className="mb-6!">
      <Descriptions.Item label="Username">{profile.username}</Descriptions.Item>
      <Descriptions.Item label="Email">{profile.email}</Descriptions.Item>
      <Descriptions.Item label="Organisations">
        <div className="flex flex-wrap gap-2">
          {profile.organizations.map((o) => (
            <Tag key={o.organizationId} color={o.organizationId === profile.activeOrganizationId ? 'blue' : 'default'}>
              {o.code} – {o.name}{o.isDefault ? ' (default)' : ''}{!o.active ? ' (inactive)' : ''}
            </Tag>
          ))}
        </div>
      </Descriptions.Item>
    </Descriptions>
  );
}

/** Own names and phone (UserManagement.md §1.1 step 5); email, username and assignments are shown read-only. */
export function MyDetailsForm({ profile, onChanged }: MyDetailsProps) {
  const [form] = Form.useForm<MyProfileValues>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(profile), [form, profile]);
  const submit = (values: MyProfileValues) => void run(() => profileService.update(profile, values), {
    success: 'Your profile was saved. The new name shows in the sidebar after the next sign-in or token refresh.',
    onError: saveErrorHandler(form, onChanged),
  }).then((saved) => saved && onChanged());

  return (
    <>
      <AccountFacts profile={profile} />
      <Form<MyProfileValues> form={form} layout="vertical" onFinish={submit} disabled={busy} className="max-w-xl">
        <div className="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
          <Form.Item name="firstName" label="First name" rules={[{ required: true, whitespace: true, message: 'Enter your first name.' }, { max: ProfileLimits.name }]}>
            <Input maxLength={ProfileLimits.name} autoComplete="given-name" />
          </Form.Item>
          <Form.Item name="lastName" label="Last name" rules={[{ required: true, whitespace: true, message: 'Enter your last name.' }, { max: ProfileLimits.name }]}>
            <Input maxLength={ProfileLimits.name} autoComplete="family-name" />
          </Form.Item>
        </div>
        <Form.Item name="phone" label="Phone" rules={[{ max: ProfileLimits.phone }]}>
          <Input maxLength={ProfileLimits.phone} autoComplete="tel" />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={busy}>Save changes</Button>
      </Form>
    </>
  );
}
