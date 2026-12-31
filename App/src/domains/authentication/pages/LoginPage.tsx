import { Alert } from 'antd';
import { Navigate } from 'react-router';
import { appConfig } from '@/config/env';
import { BrandLogo } from '@/shared/layout/BrandMark';
import { u } from '@/shared/layout/referenceScale';
import { AuthBrandPanel } from '../components/AuthBrandPanel';
import { LoginForm } from '../components/LoginForm';
import { CreateAccount, LoginDivider, LoginFooter, LoginProviders, LoginTopBar } from '../components/LoginStaticParts';
import { useAuth } from '../hooks/authContext';
import { useLoginForm } from '../hooks/useLoginForm';

/** Space below a notice (inline: antd's own margin reset would override a Tailwind utility). */
const ALERT_STYLE = { marginBottom: 16 } as const;

function LoginHeading() {
  return (
    <div className="flex flex-col items-center text-center" style={{ marginBottom: u(25) }}>
      <BrandLogo variant="gold" alt={appConfig.appName} size={u(64)} />
      <h1 className="font-semibold" style={{ margin: `${u(18)} 0 0`, fontSize: u(24.6), lineHeight: u(34), color: '#0c1226' }}>Sign in to {appConfig.appName}</h1>
      <p style={{ margin: `${u(4)} 0 0`, fontSize: u(13.2), lineHeight: u(20), color: '#43464b' }}>Enter your credentials to access your accounting dashboard</p>
    </div>
  );
}

/**
 * Sign-in page (IdentityAndAuthentication.md §1.13), a copy of docs/UI/reference/login_page.jpeg. Username, password,
 * Forgot password and Sign In work; the other elements are static. One generic message for every failed login.
 */
export default function LoginPage() {
  const { status } = useAuth();
  const { submit, submitting, error, expiredNotice, returnUrl } = useLoginForm();
  if (status === 'authenticated') {
    return <Navigate to={returnUrl} replace />; // also rendered right after signing in, so it must agree with useLoginForm
  }

  return (
    <main className="reference-scale login-page flex min-h-screen bg-white">
      <AuthBrandPanel />
      <div className="flex min-w-0 flex-1 flex-col">
        <LoginTopBar />
        <section className="m-auto max-w-[calc(100%-32px)] py-6 lg:pt-1 lg:pb-0" style={{ width: u(363) }}>
          <LoginHeading />
          {expiredNotice && !error && <Alert style={ALERT_STYLE} type="info" showIcon message="Your session has expired." />}
          {error && <Alert style={ALERT_STYLE} type="error" showIcon message={error} role="alert" />}
          <LoginProviders />
          <LoginDivider />
          <LoginForm submitting={submitting} onSubmit={(values) => void submit(values)} />
          <CreateAccount />
        </section>
        <LoginFooter />
      </div>
    </main>
  );
}
