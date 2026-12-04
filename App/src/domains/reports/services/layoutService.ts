import { requestData } from '@/shared/api/httpClient';
import type { LayoutKind, LayoutLine, LayoutReset, LayoutValidation, StatementLayout } from '../models/layoutModels';

const BASE = '/api/v1/reports/layouts';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Statement layouts of the active company (read: reports.layout.view; change: reports.layout.configure). */
export const layoutService = {
  effective: (kind: LayoutKind, signal?: AbortSignal) => requestData<StatementLayout>(`${BASE}?kind=${kind}`, withSignal(signal)),
  validate: (id: string) => requestData<LayoutValidation>(`${BASE}/${id}/validate`, { method: 'POST' }),
  customise: (kind: LayoutKind) => requestData<StatementLayout>(`${BASE}/${kind}/customise`, { method: 'POST' }),
  update: (id: string, lines: readonly LayoutLine[], rowVersion: number) =>
    requestData<StatementLayout>(`${BASE}/${id}`, { method: 'PUT', body: { lines, rowVersion } }),
  reset: (id: string) => requestData<LayoutReset>(`${BASE}/${id}/reset`, { method: 'POST' }),
};
