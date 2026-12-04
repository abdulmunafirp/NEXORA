import { Alert, Button, Descriptions, Popconfirm, Space } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAction } from '@/shared/hooks/useAction';
import { useProvisionedIdentity } from '../hooks/useProvisionedIdentity';
import type { IdentityUserStatus, UserDetail } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';
import { identityAdminService } from '../services/userService';
import { TemporaryPasswordDialog } from './TemporaryPasswordDialog';
import { formatDateTime } from '../models/formatting';
import { ActiveTag } from '@/shared/components/ActiveTag';

interface UserSecurityPanelProps {
  readonly user: UserDetail;
  readonly identity: IdentityUserStatus;
  readonly onChanged: () => void;
}

function passwordState(identity: IdentityUserStatus): string {
  if (!identity.passwordSet) return 'Not set';
  return identity.mustChangePassword ? 'Temporary (must change)' : 'Set';
}

function IdentitySummary({ user, identity }: Omit<UserSecurityPanelProps, 'onChanged'>) {
  return (
    <Descriptions size="small" bordered column={1}>
      <Descriptions.Item label="Status"><ActiveTag active={user.active} /></Descriptions.Item>
      <Descriptions.Item label="Login account">{identity.provisioned ? 'Ready' : 'Being created…'}</Descriptions.Item>
      <Descriptions.Item label="Password">{passwordState(identity)}</Descriptions.Item>
      <Descriptions.Item label="Locked until">{formatDateTime(identity.lockedUntil)}</Descriptions.Item>
      <Descriptions.Item label="Active sessions">{identity.activeSessionCount}</Descriptions.Item>
      <Descriptions.Item label="Last login">{formatDateTime(identity.lastLoginAt)}</Descriptions.Item>
      {!user.active && <Descriptions.Item label="Deactivation reason">{user.deactivatedReason}</Descriptions.Item>}
    </Descriptions>
  );
}

type Dialog = 'password';

interface SecurityActionsProps extends UserSecurityPanelProps {
  readonly busy: boolean;
  readonly act: (work: () => Promise<unknown>, success: string) => void;
  readonly open: (dialog: Dialog) => void;
}

/** The action buttons; each is shown only with its permission (the server enforces them all). */
function SecurityActions({ user, identity, busy, act, open }: Omit<SecurityActionsProps, 'onChanged'>) {
  const { has } = usePermissions();
  return (
    <Space wrap>
      {has(UserPermissions.resetPassword) && <Button onClick={() => open('password')} disabled={!identity.provisioned}>Set temporary password</Button>}
      {has(UserPermissions.edit) && <Button onClick={() => act(() => identityAdminService.unlock(user.id), 'Account unlocked.')} disabled={!identity.lockedUntil} loading={busy}>Unlock</Button>}
      {has(UserPermissions.revokeSessions) && (
        <Popconfirm title="Sign this user out everywhere?" onConfirm={() => act(() => identityAdminService.revokeSessions(user.id), 'All sessions were revoked.')}>
          <Button disabled={identity.activeSessionCount === 0}>Revoke sessions</Button>
        </Popconfirm>
      )}
    </Space>
  );
}

/** While the login account is being created: the panel updates by itself; after the maximum wait a Refresh link. */
function ProvisioningNotice({ timedOut, onRetry }: { readonly timedOut: boolean; readonly onRetry: () => void }) {
  if (!timedOut) {
    return <Alert type="info" showIcon message="The login account is being created. Set temporary password becomes available automatically in a few seconds." />;
  }
  return (
    <Alert type="warning" showIcon message="The login account is taking longer than usual to be created."
      action={<Button size="small" onClick={onRetry}>Refresh</Button>} />
  );
}

/** Reloads the user once when the account became ready while the panel was open (status tag in the header). */
function useReadyNotice(loadedReady: boolean, ready: boolean, onChanged: () => void) {
  const notified = useRef(loadedReady);
  useEffect(() => {
    if (!ready || notified.current) return;
    notified.current = true;
    onChanged();
  }, [ready, onChanged]);
}

/**
 * Credential actions (UserManagement.md §1.6): temporary password, unlock, revoke sessions. Deactivate / reactivate
 * are row actions of the user list (next_step.md R1). Every action is enforced and audited by the server.
 */
export function UserSecurityPanel({ user, identity: loaded, onChanged }: UserSecurityPanelProps) {
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const { identity, timedOut, retry } = useProvisionedIdentity(user.id, loaded);
  useReadyNotice(loaded.provisioned, identity.provisioned, onChanged);
  const { run, busy } = useAction();
  const act = (work: () => Promise<unknown>, success: string) => void run(work, { success }).then(onChanged);
  const closeDialog = (changed: boolean) => {
    setDialog(null);
    if (changed) onChanged();
  };

  return (
    <div className="flex flex-col gap-4">
      {!identity.provisioned && <ProvisioningNotice timedOut={timedOut} onRetry={retry} />}
      <IdentitySummary user={user} identity={identity} />
      <SecurityActions user={user} identity={identity} busy={busy} act={act} open={setDialog} />
      {dialog === 'password' && <TemporaryPasswordDialog userId={user.id} username={user.username} onClose={closeDialog} />}
    </div>
  );
}
