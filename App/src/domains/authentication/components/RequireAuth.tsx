import { Spin } from 'antd';
import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router';
import { useAuth } from '../hooks/authContext';
import { loginUrl } from '../navigation/returnUrl';

/**
 * Route guard (§1.13): waits for the silent session restore, then shows the protected content or sends the user to
 * /login with the current location as return URL (and the "session expired" notice when it ended on its own). After a
 * sign-out the user goes to the public page at "/" instead.
 */
export function RequireAuth({ children }: { readonly children: ReactNode }) {
  const { status, session, sessionExpired, signedOut } = useAuth();
  const location = useLocation();
  if (status === 'initializing') {
    return (
      <div className="flex min-h-screen items-center justify-center" aria-busy="true">
        <Spin size="large" />
      </div>
    );
  }
  if (status === 'anonymous' && signedOut && `${location.pathname}${location.search}` !== '/') {
    return <Navigate to="/" replace />;
  }
  if (status === 'anonymous') {
    return <Navigate to={loginUrl(`${location.pathname}${location.search}`, sessionExpired)} replace />;
  }
  if (session?.claims.setupSession) {
    // The temporary setup account has no organisation yet: only the setup page works for it.
    return <Navigate to="/setup" replace />;
  }
  return children;
}
