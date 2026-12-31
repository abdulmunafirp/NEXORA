import { Form, Typography } from 'antd';
import { Navigate, useLocation, useNavigate } from 'react-router';
import { AuthPageLayout } from '../components/AuthPageLayout';
import { ChangePasswordForm } from '../components/ChangePasswordForm';
import { useChangePassword, type ChangePasswordValues } from '../hooks/useChangePassword';
import { safeReturnUrl } from '../navigation/returnUrl';

interface ForcedChangeState {
  readonly username?: string;
  readonly rememberMe?: boolean;
  readonly returnUrl?: string;
}

/**
 * Forced password change after PASSWORD_CHANGE_REQUIRED (IdentityAndAuthentication.md §1.8). The username arrives in
 * the router state from the login page (never in storage or the URL); without it the user goes back to sign in.
 */
export default function ChangePasswordPage() {
  const navigate = useNavigate();
  const state = (useLocation().state ?? {}) as ForcedChangeState;
  const [form] = Form.useForm<ChangePasswordValues>();
  const username = state.username ?? '';
  const { submit, submitting, failure } = useChangePassword({ username, rememberMe: state.rememberMe === true }, () => void navigate(safeReturnUrl(state.returnUrl), { replace: true }));
  if (!username) {
    return <Navigate to="/login" replace />;
  }

  return (
    <AuthPageLayout title="Change your password" subtitle="Your password is temporary. Choose a new one to continue.">
      <Typography.Paragraph type="secondary" className="mb-4!">Account: <Typography.Text strong>{username}</Typography.Text></Typography.Paragraph>
      <ChangePasswordForm form={form} username={username} submitting={submitting} failure={failure} submitLabel="Change password and sign in" onSubmit={(values) => void submit(values)} />
    </AuthPageLayout>
  );
}
