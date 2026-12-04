import { App, Form, Modal } from 'antd';
import { useChangePassword, type ChangePasswordValues } from '../hooks/useChangePassword';
import { ChangePasswordForm } from './ChangePasswordForm';

interface ChangePasswordDialogProps {
  readonly open: boolean;
  readonly onClose: () => void;
}

/**
 * Voluntary change form and workflow (also embedded in the profile page). Unmount it to start empty again: the dialog
 * does so when it closes.
 */
export function VoluntaryChangePassword({ onDone }: { readonly onDone: () => void }) {
  const { message } = App.useApp();
  const [form] = Form.useForm<ChangePasswordValues>();
  const { submit, submitting, failure } = useChangePassword(undefined, () => {
    void message.success('Your password was changed. Other sessions were signed out.');
    onDone();
  });

  // The token carries no username; the server checks "must not contain the username".
  return <ChangePasswordForm form={form} username="" submitting={submitting} failure={failure} submitLabel="Change password" onSubmit={(values) => void submit(values)} />;
}

/**
 * Voluntary password change for the signed-in user (§1.8): the user comes from the access token. The server ends the
 * user's other sessions and keeps this one.
 */
export function ChangePasswordDialog({ open, onClose }: ChangePasswordDialogProps) {
  return (
    <Modal title="Change password" open={open} onCancel={onClose} footer={null} destroyOnHidden>
      {open && <VoluntaryChangePassword onDone={onClose} />}
    </Modal>
  );
}
