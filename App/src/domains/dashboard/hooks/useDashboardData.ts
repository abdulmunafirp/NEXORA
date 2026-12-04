import { useCallback } from 'react';
import { approvalService } from '@/domains/accounts/services/approvalService';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { DashboardPermissions, type DashboardFilter } from '../models/dashboardModels';
import { dashboardService } from '../services/dashboardService';

/** Reporting widgets of the dashboard for the applied filter (reloads when the filter changes). */
export function useDashboard(filter: DashboardFilter) {
  return useAsyncData((signal) => dashboardService.dashboard(filter, signal), [filter]);
}

/** Filter-bar data: financial years, periods and the caller's branches. */
export function useDashboardForm() {
  return useAsyncData((signal) => dashboardService.form(signal), []);
}

async function loadAttention(canApprove: boolean, canSeeExceptions: boolean, signal: AbortSignal) {
  const [approvals, exceptions] = await Promise.all([
    canApprove ? approvalService.mine(signal) : Promise.resolve(null),
    canSeeExceptions ? dashboardService.openPostingExceptions(signal) : Promise.resolve(null),
  ]);
  return { approvals, exceptions };
}

/**
 * Needs attention (ManagementDashboard.md §2.4): live data of Workflow and the Engine, not date-filtered. Each part is
 * loaded only with its permission; the card has its own error state, so an outage there leaves the other widgets alone.
 */
export function useNeedsAttention(refreshKey: number) {
  const { has } = usePermissions();
  const canApprove = has(DashboardPermissions.approvals);
  const canSeeExceptions = has(DashboardPermissions.postingExceptions);
  const load = useCallback((signal: AbortSignal) => loadAttention(canApprove, canSeeExceptions, signal), [canApprove, canSeeExceptions]);
  const data = useAsyncData(load, [load, refreshKey]);
  return { ...data, visible: canApprove || canSeeExceptions };
}
