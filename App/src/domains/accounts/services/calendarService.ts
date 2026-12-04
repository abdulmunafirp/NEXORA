import { requestData } from '@/shared/api/httpClient';
import type { CreateYearRequest, FinancialPeriod, FinancialYear, PeriodAction, PeriodStatusChange, YearCloseChecklist } from '../models/calendarModels';

const ACCOUNTS = '/api/v1/accounts';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Financial years and periods API of the Accounting Configuration service (through the gateway). */
export const calendarService = {
  years: (signal?: AbortSignal) => requestData<FinancialYear[]>(`${ACCOUNTS}/years`, withSignal(signal)),
  createYear: (request: CreateYearRequest) => requestData<FinancialYear>(`${ACCOUNTS}/years`, { method: 'POST', body: request }),
  closeChecklist: (yearId: string, signal?: AbortSignal) =>
    requestData<YearCloseChecklist>(`${ACCOUNTS}/years/${encodeURIComponent(yearId)}/close-checklist`, withSignal(signal)),
  closeYear: (year: FinancialYear) =>
    requestData<FinancialYear>(`${ACCOUNTS}/years/${encodeURIComponent(year.id)}/close`, { method: 'POST', body: { rowVersion: year.rowVersion } }),
  reopenYear: (year: FinancialYear, reason: string) =>
    requestData<FinancialYear>(`${ACCOUNTS}/years/${encodeURIComponent(year.id)}/reopen`, { method: 'POST', body: { rowVersion: year.rowVersion, reason } }),
  periods: (yearId: string, signal?: AbortSignal) =>
    requestData<FinancialPeriod[]>(`${ACCOUNTS}/years/${encodeURIComponent(yearId)}/periods`, withSignal(signal)),
  history: (periodId: string, signal?: AbortSignal) =>
    requestData<PeriodStatusChange[]>(`${ACCOUNTS}/periods/${encodeURIComponent(periodId)}/history`, withSignal(signal)),
  changeStatus: (period: FinancialPeriod, action: PeriodAction, reason?: string) =>
    requestData<FinancialPeriod>(`${ACCOUNTS}/periods/${encodeURIComponent(period.id)}/${action}`, {
      method: 'POST',
      body: { rowVersion: period.rowVersion, reason: reason ?? null },
    }),
};
