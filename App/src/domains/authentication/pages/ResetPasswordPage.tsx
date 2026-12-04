import { Alert, Button, Form, Input, Result } from 'antd';
import type { RuleObject } from 'antd/es/form';
import { Link } from 'react-router';
import { AuthPageLayout } from '../components/AuthPageLayout';
import { useResetPassword, type ResetPasswordValues } from '../hooks/useResetPassword';
import { PASSWORD_MAX_LENGTH, PASSWORD_POLICY_HINT, passwordPolicyViolations } from '../validations/passwordPolicy';

const policyRule = {
  validator: (_: RuleObject, value: string | undefined) => {
    const broken = passwordPolicyViolations(value ?? '', '');
    return broken.length === 0 ? Promise.resolve() : Promise.reject(new Error(`Missing: ${broken.join(', ')}.`));
  },
};

function ResetForm({ onSubmit, submitting }: { readonly onSubmit: (v: ResetPasswordValues) => void; readonly submitting: boolean }) {
  const [form] = Form.useForm<ResetPasswordValues>();
  const confirmRule = {
    validator: (_: RuleObject, value: string | undefined) =>
      !value || value === form.getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('The passwords do not match.')),
  };
  return (
    <Form<ResetPasswordValues> form={form} layout="vertical" requiredMark={false} onFinish={onSubmit} disabled={submitting}>
      <Form.Item name="newPassword" label="New password" extra={PASSWORD_POLICY_HINT} rules={[{ required: true, message: 'Enter a new password.' }, policyRule]}>
        <Input.Password autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} autoFocus />
      </Form.Item>
      <Form.Item name="confirmPassword" label="Confirm new password" dependencies={['newPassword']} rules={[{ required: true, message: 'Confirm the new password.' }, confirmRule]}>
        <Input.Password autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={submitting}>Set new password</Button>
    </Form>
  );
}

/** Phase 3 C8: set a new password with the emailed link (single use, short-lived); every session is signed out. */
export default function ResetPasswordPage() {
  const { phase, submitting, failure, submit } = useResetPassword();
  if (phase === 'done') {
    return (
      <AuthPageLayout title="Password changed" subtitle="Every open session was signed out.">
        <Result status="success" title="Your password was changed." extra={<Link to="/login">Sign in</Link>} />
      </AuthPageLayout>
    );
  }
  if (phase === 'invalid') {
    return (
      <AuthPageLayout title="Link not valid" subtitle="The reset link is invalid, already used or expired.">
        <Result status="warning" title="Request a new link to reset your password." extra={<Link to="/forgot-password">Request a new link</Link>} />
      </AuthPageLayout>
    );
  }
  return (
    <AuthPageLayout title="Set a new password" subtitle="Choose a new password for your account.">
      {failure && <Alert className="mb-4" type="error" showIcon role="alert" message={failure.message}
        description={failure.rules.length > 0 ? <ul className="m-0 pl-4">{failure.rules.map((r) => <li key={r}>{r}</li>)}</ul> : undefined} />}
      <ResetForm onSubmit={(v) => void submit(v)} submitting={submitting} />
    </AuthPageLayout>
  );
}