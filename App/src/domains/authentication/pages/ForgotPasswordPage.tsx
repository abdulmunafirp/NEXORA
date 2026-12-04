import { ArrowLeftOutlined, MailOutlined, UserOutlined } from '@ant-design/icons';
import { Alert, Button, Form, Input } from 'antd';
import { Link } from 'react-router';
import { AuthPageLayout } from '../components/AuthPageLayout';
import { useForgotPassword } from '../hooks/useForgotPassword';

const ALERT_STYLE = { marginBottom: 24 } as const;
const SENT_MESSAGE = 'If the account exists, an email with a reset link has been sent. The link is valid for a short time and works once.';

interface ForgotValues {
  readonly usernameOrEmail: string;
}

/** Phase 3 C8: request a reset link by username or email; the answer never tells whether the account exists. */
export default function ForgotPasswordPage() {
  const { sent, submitting, error, submit } = useForgotPassword();

  return (
    <AuthPageLayout title="Forgot password" subtitle="Enter your username or email address to receive a reset link.">
      {sent && <Alert style={ALERT_STYLE} type="success" showIcon message={SENT_MESSAGE} role="status" />}
      {error && <Alert style={ALERT_STYLE} type="error" showIcon message={error} role="alert" />}
      {!sent && (
        <Form<ForgotValues> layout="vertical" requiredMark={false} onFinish={(v) => void submit(v.usernameOrEmail)} disabled={submitting} size="large">
          <Form.Item name="usernameOrEmail" rules={[{ required: true, whitespace: true, message: 'Enter your username or email address.' }, { max: 320 }]}>
            <Input prefix={<UserOutlined className="mr-1 text-base text-ink-muted" />} placeholder="Username or email" aria-label="Username or email" autoComplete="username" autoFocus maxLength={320} />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={submitting} icon={<MailOutlined />}>Send reset link</Button>
        </Form>
      )}
      <Link to="/login" className="mt-4 inline-flex items-center gap-1"><ArrowLeftOutlined /> Back to sign in</Link>
    </AuthPageLayout>
  );
}