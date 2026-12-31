import { Spin } from 'antd';
import { lazy, Suspense, type ReactNode } from 'react';
import { createBrowserRouter, RouterProvider } from 'react-router';
import { RequireAuth } from '@/domains/authentication/components/RequireAuth';
import { RequirePermission } from '@/domains/authentication/components/RequirePermission';
import { PublicLanding } from '@/domains/landing/components/PublicLanding';
import { RequireSetupSession } from '@/domains/setup/components/RequireSetupSession';
import { AppLayout } from '@/shared/layout/AppLayout';
import { NotFoundPage } from '@/shared/pages/NotFoundPage';
import { RouteErrorPage } from '@/shared/pages/RouteErrorPage';
import { appRoutes } from './routeConfig';
import { LedgerRedirect, PartiesRedirect, TrialBalanceRedirect } from './routeRedirects';

const LoginPage = lazy(() => import('@/domains/authentication/pages/LoginPage'));
const ChangePasswordPage = lazy(() => import('@/domains/authentication/pages/ChangePasswordPage'));
// Phase 3 C8: self-service password reset (public).
const ForgotPasswordPage = lazy(() => import('@/domains/authentication/pages/ForgotPasswordPage'));
const ResetPasswordPage = lazy(() => import('@/domains/authentication/pages/ResetPasswordPage'));
// First-time setup by the temporary setup account (TemporarySetupAccount.md); outside the application shell.
const SetupPage = lazy(() => import('@/domains/setup/pages/SetupPage'));

function PublicPage({ children }: { readonly children: ReactNode }) {
  return <Suspense fallback={<Spin className="mt-24 block" />}>{children}</Suspense>;
}

/**
 * Public routes (sign-in, forced password change, forgot / reset password) and the protected application shell. Every route in
 * {@link appRoutes} requires a signed-in user (RequireAuth) and, when it declares one, its permission
 * (RequirePermission → access-denied page; RolePermissionManagement.md §1.7). Visitors without a session see the public
 * homepage at "/" (PublicLanding).
 */
const router = createBrowserRouter([
  { path: '/login', element: <PublicPage><LoginPage /></PublicPage>, errorElement: <RouteErrorPage /> },
  { path: '/change-password', element: <PublicPage><ChangePasswordPage /></PublicPage>, errorElement: <RouteErrorPage /> },
  { path: '/forgot-password', element: <PublicPage><ForgotPasswordPage /></PublicPage>, errorElement: <RouteErrorPage /> },
  { path: '/reset-password', element: <PublicPage><ResetPasswordPage /></PublicPage>, errorElement: <RouteErrorPage /> },
  { path: '/setup', element: <RequireSetupSession><PublicPage><SetupPage /></PublicPage></RequireSetupSession>, errorElement: <RouteErrorPage /> },
  {
    element: (
      <PublicLanding>
        <RequireAuth>
          <AppLayout />
        </RequireAuth>
      </PublicLanding>
    ),
    errorElement: <RouteErrorPage />,
    children: [
      ...appRoutes.map(({ path, component: Page, requiredPermission }) => ({
        path,
        element: <RequirePermission permission={requiredPermission}><Page /></RequirePermission>,
      })),
      // Phase 3 C6 (E-C6-1): the Engine screens moved to Reports; old links keep working.
      { path: '/accounts/ledger', element: <LedgerRedirect /> },
      { path: '/accounts/trial-balance', element: <TrialBalanceRedirect /> },
      // Phase 4 C1 (E-C1-7): customers and suppliers moved to Masters.
      { path: '/accounts/parties', element: <PartiesRedirect /> },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
]);

export function AppRouter() {
  return <RouterProvider router={router} />;
}
