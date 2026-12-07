import { Spin } from 'antd';
import type { ReactNode } from 'react';
import { Navigate } from 'react-router';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { loginUrl } from '@/domains/authentication/navigation/returnUrl';

/**
 * Guard of /setup: only a setup session (temporary setup account without an organisation) sees the setup page;
 * anonymous visitors sign in first, every other signed-in user goes to the application.
 */
export function RequireSetupSession({ children }: { readonly children: ReactNode }) {
  const { status, session, sessionExpired } = useAuth();
  if (status === 'initializing') {
    return (
      <div className="flex min-h-screen items-center justify-center" aria-busy="true">
        <Spin size="large" />
      </div>
    );
  }
  if (status === 'anonymous') {
    return <Navigate to={loginUrl('/setup', sessionExpired)} replace />;
  }
  if (!session?.claims.setupSession) {
    return <Navigate to="/" replace />;
  }
  return children;
}
