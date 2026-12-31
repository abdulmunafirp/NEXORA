import { Button, Checkbox, Form, Input } from 'antd';
import { Link } from 'react-router';
import { u } from '@/shared/layout/referenceScale';
import type { LoginValues } from '../hooks/useLoginForm';
import { UserIcon, PasswordHiddenIcon, PasswordShownIcon } from './LoginIcons';

interface LoginFormProps {
  readonly submitting: boolean;
  readonly onSubmit: (values: LoginValues) => void;
}

const SUBMIT_STYLE = { height: u(34), marginTop: u(20), borderRadius: u(7), fontSize: u(13.6), fontWeight: 500, background: 'var(--color-brand-primary)' } as const;

const INITIAL_VALUES = { rememberMe: false } as const;

const passwordIcon = (visible: boolean) => (visible ? <PasswordShownIcon /> : <PasswordHiddenIcon />);

/** The working part of the sign-in page. The login name is sent as the username. */
export function LoginForm({ submitting, onSubmit }: LoginFormProps) {
  return (
    <Form<LoginValues> className="login-form" layout="vertical" requiredMark={false} initialValues={INITIAL_VALUES} onFinish={onSubmit} disabled={submitting}>
      <Form.Item name="username" label="Login Name" rules={[{ required: true, whitespace: true, message: 'Enter your login name.' }, { max: 100 }]}>
        <Input prefix={<UserIcon />} autoComplete="username" autoFocus maxLength={100} />
      </Form.Item>
      <Form.Item name="password" label="Password" rules={[{ required: true, message: 'Enter your password.' }, { max: 256 }]}>
        <Input.Password iconRender={passwordIcon} autoComplete="current-password" maxLength={256} />
      </Form.Item>
      <div className="flex items-center justify-between" style={{ fontSize: u(13.1), lineHeight: u(18), color: '#1b2030' }}>
        <Form.Item name="rememberMe" valuePropName="checked" noStyle><Checkbox>Remember me</Checkbox></Form.Item>
        <Link to="/forgot-password">Forgot password?</Link>
      </div>
      <Button type="primary" htmlType="submit" block loading={submitting} style={SUBMIT_STYLE}>Sign In</Button>
    </Form>
  );
}
