import { Form, Input, Modal } from 'antd';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { UserLimits, type UserVersion } from '../models/userModels';
import { userService } from '../services/userService';

interface DeactivateUserDialogProps {
  readonly user: UserVersion;
  readonly onClose: (changed: boolean) => void;
}

/** Deactivation with a mandatory reason (UserManagement.md §1.3). The Identity Service ends every session of the user. */
export function DeactivateUserDialog({ user, onClose }: DeactivateUserDialogProps) {
  const [form] = Form.useForm<{ reason: string }>();
  const { run, busy } = useAction();
  const submit = ({ reason }: { reason: string }) => void run(() => userService.deactivate(user, reason.trim()), {
    success: `${user.username} was deactivated and signed out everywhere.`,
    onError: (error) => applyFieldErrors(form, error),
  }).then((done) => done && onClose(true));

  return (
    <Modal open title={`Deactivate ${user.username}`} okText="Deactivate" okButtonProps={{ danger: true }} confirmLoading={busy} onOk={() => form.submit()} onCancel={() => onClose(false)} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
        <Form.Item name="reason" label="Reason" rules={[{ required: true, whitespace: true, message: 'Enter the reason.' }, { min: UserLimits.reasonMin, max: UserLimits.reasonMax, message: `Between ${UserLimits.reasonMin} and ${UserLimits.reasonMax} characters.` }]}>
          <Input.TextArea rows={3} maxLength={UserLimits.reasonMax} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
