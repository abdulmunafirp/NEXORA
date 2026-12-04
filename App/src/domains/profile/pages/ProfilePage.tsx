import { Card, Skeleton, Tabs } from 'antd';
import { useState } from 'react';
import { VoluntaryChangePassword } from '@/domains/authentication/components/ChangePasswordDialog';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AvatarEditor } from '../components/AvatarEditor';
import { MyDetailsForm } from '../components/MyDetailsForm';
import { MyLoginHistory } from '../components/MyLoginHistory';
import { useMyProfile } from '../hooks/useProfileData';

/** Change profile (next_step.md R2): own picture plus the own details form. */
function ChangeProfileTab() {
  const { state, reload } = useMyProfile();
  if (state.phase === 'failed' && !state.data) {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  if (!state.data) {
    return <Skeleton active paragraph={{ rows: 6 }} />;
  }
  return (
    <>
      <AvatarEditor userId={state.data.id} name={state.data.displayName} />
      <MyDetailsForm profile={state.data} onChanged={() => void reload()} />
    </>
  );
}

/** The form is remounted after a successful change, so it starts empty again. */
function PasswordTab() {
  const [round, setRound] = useState(0);
  return (
    <div className="max-w-md">
      <VoluntaryChangePassword key={round} onDone={() => setRound((value) => value + 1)} />
    </div>
  );
}

/**
 * Own profile (UserManagement.md §1.6): change profile (picture and details), change password and own login history.
 * The organisation switcher is in the header. Any signed-in user.
 */
export default function ProfilePage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="My profile" subtitle="Your details, password and recent sign-ins." />
      <Card>
        <Tabs items={[
          { key: 'details', label: 'Change profile', children: <ChangeProfileTab /> },
          { key: 'password', label: 'Change password', children: <PasswordTab /> },
          { key: 'history', label: 'Login history', children: <MyLoginHistory /> },
        ]} />
      </Card>
    </div>
  );
}
