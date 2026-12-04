import { Alert, Button, Form, Input, type FormInstance } from 'antd';
import type { RuleObject } from 'antd/es/form';
import type { ChangePasswordFailure, ChangePasswordValues } from '../hooks/useChangePassword';
import { PASSWORD_MAX_LENGTH, PASSWORD_POLICY_HINT, passwordPolicyViolations } from '../validations/passwordPolicy';

interface ChangePasswordFormProps {
  readonly form: FormInstance<ChangePasswordValues>;
  readonly username: string;
  readonly submitting: boolean;
  readonly failure: ChangePasswordFailure | null;
  readonly submitLabel: string;
  readonly onSubmit: (values: ChangePasswordValues) => void;
}

function policyRule(username: string) {
  return {
    validator: (_: RuleObject, value: string | undefined) => {
      const broken = passwordPolicyViolations(value ?? '', username);
      return broken.length === 0 ? Promise.resolve() : Promise.reject(new Error(`Missing: ${broken.join(', ')}.`));
    },
  };
}

function confirmRule(form: FormInstance<ChangePasswordValues>) {
  return {
    validator: (_: RuleObject, value: string | undefined) =>
      !value || value === form.getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('The passwords do not match.')),
  };
}

function FailureAlert({ failure }: { readonly failure: ChangePasswordFailure }) {
  const description = failure.rules.length > 0 ? <ul className="m-0 pl-4">{failure.rules.map((rule) => <li key={rule}>{rule}</li>)}</ul> : undefined;
  return <Alert className="mb-4" type="error" showIcon role="alert" message={failure.message} description={description} />;
}

/** Current, new and confirmation fields with the client-side policy check (the server checks again, incl. history). */
export function ChangePasswordForm({ form, username, submitting, failure, submitLabel, onSubmit }: ChangePasswordFormProps) {
  return (
    <Form<ChangePasswordValues> form={form} layout="vertical" requiredMark={false} onFinish={onSubmit} disabled={submitting}>
      {failure && <FailureAlert failure={failure} />}
      <Form.Item name="currentPassword" label="Current password" rules={[{ required: true, message: 'Enter the current password.' }]}>
        <Input.Password autoComplete="current-password" maxLength={256} />
      </Form.Item>
      <Form.Item name="newPassword" label="New password" extra={PASSWORD_POLICY_HINT} rules={[{ required: true, message: 'Enter a new password.' }, policyRule(username)]}>
        <Input.Password autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} />
      </Form.Item>
      <Form.Item name="confirmPassword" label="Confirm new password" dependencies={['newPassword']} rules={[{ required: true, message: 'Confirm the new password.' }, confirmRule(form)]}>
        <Input.Password autoComplete="new-password" maxLength={PASSWORD_MAX_LENGTH} />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={submitting}>{submitLabel}</Button>
    </Form>
  );
}
