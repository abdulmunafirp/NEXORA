import { ArrowRightOutlined, LockOutlined, UserOutlined } from '@ant-design/icons';
import { Alert, Button, Form, Input } from 'antd';
import { Link, Navigate } from 'react-router';
import { appConfig } from '@/config/env';
import { AuthPageLayout } from '../components/AuthPageLayout';
import { useAuth } from '../hooks/authContext';
import { useLoginForm, type LoginValues } from '../hooks/useLoginForm';

/** Space below a notice (inline: antd's own margin reset would override a Tailwind utility). */
const ALERT_STYLE = { marginBottom: 24 } as const;

/**
 * Sign-in page (IdentityAndAuthentication.md §1.13; layout after docs/sample-login.jpeg). One generic message for every
 * failed login. Fields show placeholders instead of visible labels; each keeps an accessible name.
 */
export default function LoginPage() {
  const { status } = useAuth();
  const { submit, submitting, error, expiredNotice } = useLoginForm();
  if (status === 'authenticated') {
    return <Navigate to="/" replace />;
  }

  return (
    <AuthPageLayout title="Welcome Back" subtitle={`Sign in to your ${appConfig.appName} account`}>
      {expiredNotice && !error && <Alert style={ALERT_STYLE} type="info" showIcon message="Your session has expired." />}
      {error && <Alert style={ALERT_STYLE} type="error" showIcon message={error} role="alert" />}
      <Form<LoginValues> layout="vertical" requiredMark={false} onFinish={(values) => void submit(values)} disabled={submitting} size="large">
        <Form.Item name="username" rules={[{ required: true, whitespace: true, message: 'Enter your username.' }, { max: 100 }]}>
          <Input prefix={<UserOutlined className="mr-1 text-base text-ink-muted" />} placeholder="Username" aria-label="Username" autoComplete="username" autoFocus maxLength={100} />
        </Form.Item>
        <Form.Item name="password" rules={[{ required: true, message: 'Enter your password.' }, { max: 256 }]}>
          <Input.Password prefix={<LockOutlined className="mr-1 text-base text-ink-muted" />} placeholder="Password" aria-label="Password" autoComplete="current-password" maxLength={256} />
        </Form.Item>
        <div className="-mt-2 mb-2 text-right">
          <Link to="/forgot-password">Forgot password?</Link>
        </div>
        <Button type="primary" htmlType="submit" block loading={submitting} icon={<ArrowRightOutlined />} iconPlacement="end" className="mt-2">
          Sign In
        </Button>
      </Form>
    </AuthPageLayout>
  );
}
