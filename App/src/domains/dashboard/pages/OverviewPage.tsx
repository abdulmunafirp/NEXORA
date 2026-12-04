import { Skeleton, Typography } from 'antd';
import { lazy, Suspense } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { SystemHealthCard } from '@/domains/system-status/components/SystemHealthCard';
import { EnvironmentCard } from '../components/EnvironmentCard';
import { DashboardPermissions } from '../models/dashboardModels';

/** Loaded on demand: users without the dashboard permission never download the chart library. */
const ManagementDashboard = lazy(() => import('../components/ManagementDashboard').then((m) => ({ default: m.ManagementDashboard })));

/** Platform status for users without the dashboard: the gateway health and the environment details. */
function PlatformStatus() {
  return (
    <section className="mx-auto flex max-w-7xl flex-col gap-6">
      <header>
        <Typography.Title level={3} className="mb-1!">Overview</Typography.Title>
        <Typography.Text type="secondary">Platform status for the NEXORA services you are connected to.</Typography.Text>
      </header>
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <SystemHealthCard />
        <EnvironmentCard />
      </div>
    </section>
  );
}

/**
 * Landing page. Holders of reports.dashboard.view see only the management dashboard (C11, E-C11-1; the platform status
 * section was removed for them at the G3 review); everyone else sees the platform status.
 */
export default function OverviewPage() {
  const { has } = usePermissions();
  if (!has(DashboardPermissions.view)) return <PlatformStatus />;
  return (
    // Full content width (no centred max-width): the cards use every pixel beside the navigation; the shell keeps its gutter.
    <div className="w-full">
      <Suspense fallback={<Skeleton active paragraph={{ rows: 6 }} />}><ManagementDashboard /></Suspense>
    </div>
  );
}
