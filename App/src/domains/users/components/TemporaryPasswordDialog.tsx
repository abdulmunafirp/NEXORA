import { Alert, Button, Modal, Typography } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { identityAdminService } from '../services/userService';

interface TemporaryPasswordDialogProps {
  readonly userId: string;
  readonly username: string;
  readonly onClose: (changed: boolean) => void;
}

/**
 * Generates a temporary password and shows it once (UserManagement.md §1.4, Q1). The value only lives in this dialog's
 * state: it is not logged, stored or sent anywhere else, and it is gone when the dialog closes.
 */
export function TemporaryPasswordDialog({ userId, username, onClose }: TemporaryPasswordDialogProps) {
  const { run, busy } = useAction();
  const [password, setPassword] = useState<string | null>(null);
  const generate = () => void run(() => identityAdminService.setTemporaryPassword(userId)).then((r) => r && setPassword(r.temporaryPassword));
  const footer = password
    ? <Button type="primary" onClick={() => onClose(true)}>I have copied it</Button>
    : [<Button key="cancel" onClick={() => onClose(false)}>Cancel</Button>, <Button key="ok" type="primary" danger loading={busy} onClick={generate}>Set temporary password</Button>];

  return (
    <Modal open title={`Temporary password for ${username}`} footer={footer} closable={!password} maskClosable={false} onCancel={() => onClose(false)} destroyOnHidden>
      {password ? <PasswordShownOnce password={password} /> : (
        <Typography.Paragraph>
          A new temporary password replaces the current one, clears a lockout and signs the user out everywhere. The user must change it at the next sign-in.
        </Typography.Paragraph>
      )}
    </Modal>
  );
}

function PasswordShownOnce({ password }: { readonly password: string }) {
  return (
    <div className="flex flex-col gap-4">
      <Alert type="warning" showIcon message="Copy this password now. It is shown only once and cannot be displayed again." />
      <Typography.Text code copyable={{ text: password, tooltips: ['Copy', 'Copied'] }} className="text-base">{password}</Typography.Text>
      <Typography.Text type="secondary">Give it to the user through a secure channel. Email delivery arrives with the Notification Service.</Typography.Text>
    </div>
  );
}
