import type { PostingException } from '@/domains/accounts/models/postingExceptionModels';
import type { ReportForm } from '@/domains/reports/models/reportModels';
import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { Dashboard, DashboardFilter } from '../models/dashboardModels';

const REPORTS = '/api/v1/reports';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Dashboard APIs (Reporting) and the read-only Needs attention source of the Engine. */
export const dashboardService = {
  /** Financial years, periods and the caller's branches for the filter bar (needs reports.dashboard.view). */
  form: (signal?: AbortSignal) => requestData<ReportForm>(`${REPORTS}/form?report=dashboard`, withSignal(signal)),

  dashboard: (filter: DashboardFilter, signal?: AbortSignal) => {
    const query = new URLSearchParams({ from: filter.from, to: filter.to });
    filter.unitIds.forEach((id) => query.append('unitIds', id));
    return requestData<Dashboard>(`${REPORTS}/dashboard?${query}`, withSignal(signal));
  },

  /** Open posting exceptions: the total and the first page (the platform page limit is 100). */
  openPostingExceptions: (signal?: AbortSignal) =>
    requestData<PagedResult<PostingException>>('/api/v1/accounts/posting-exceptions?status=Open&pageSize=100', withSignal(signal)),
};
