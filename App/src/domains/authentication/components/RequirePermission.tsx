import { Skeleton } from 'antd';
import type { ReactNode } from 'react';
import { Navigate } from 'react-router';
import { LoadError } from '@/shared/components/LoadError';
import { usePermissions } from '../hooks/permissionsContext';

interface RequirePermissionProps {
  /** Permission key the page needs; pages without one only need a signed-in user. */
  readonly permission: string | undefined;
  readonly children: ReactNode;
}

/**
 * Page guard by permission (RolePermissionManagement.md §1.7): waits for the effective permissions, then shows the
 * page or the access-denied page. A UI convenience only: the API enforces every permission itself.
 */
export function RequirePermission({ permission, children }: RequirePermissionProps) {
  const { status, error, has, reload } = usePermissions();
  if (!permission) {
    return children;
  }
  if (status === 'failed') {
    return <LoadError error={error} onRetry={() => void reload()} />;
  }
  if (status !== 'loaded') {
    return <Skeleton active paragraph={{ rows: 6 }} />;
  }
  return has(permission) ? children : <Navigate to="/access-denied" replace />;
}
