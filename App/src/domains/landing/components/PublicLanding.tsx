import { Spin } from 'antd';
import { lazy, Suspense, type ReactNode } from 'react';
import { useLocation } from 'react-router';
import { useAuth } from '@/domains/authentication/hooks/authContext';

const HomePage = lazy(() => import('@/domains/home/pages/HomePage'));

/**
 * Shows the public homepage to visitors who open the plain application address without a session. Everything else goes to
 * the wrapped guard unchanged: signed-in users see the dashboard at "/", deep links and expired sessions go to sign-in.
 */
export function PublicLanding({ children }: { readonly children: ReactNode }) {
  const { status, sessionExpired } = useAuth();
  const { pathname, search } = useLocation();
  if (status !== 'anonymous' || sessionExpired || pathname !== '/' || search !== '') {
    return children;
  }
  return <Suspense fallback={<Spin className="mt-24 block" />}><HomePage /></Suspense>;
}
