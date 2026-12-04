import dayjs, { type Dayjs } from 'dayjs';
import { datePattern } from '@/shared/formatting/dateFormat';
import type { AuditCriteria } from './auditModels';

/**
 * Values of the filter form. The range is inclusive calendar days in the browser's time zone. Category and outcome are
 * column filters of the table.
 */
export interface AuditFilterValues {
  readonly range: [Dayjs, Dayjs];
  readonly userId?: string;
  readonly action?: string;
  readonly entityType?: string;
  readonly entityId?: string;
  readonly correlationId?: string;
}

/** Default: the last 7 days including today. */
export function defaultFilterValues(): AuditFilterValues {
  return { range: [dayjs().subtract(6, 'day').startOf('day'), dayjs().startOf('day')] };
}

/** Start of the first day and start of the day after the last day (the API's `to` is exclusive). */
export function rangeToInstants([start, end]: readonly [Dayjs, Dayjs]): { from: string; to: string } {
  return { from: start.startOf('day').toISOString(), to: end.add(1, 'day').startOf('day').toISOString() };
}

/** Number of calendar days the range covers. */
export function rangeDays([start, end]: readonly [Dayjs, Dayjs]): number {
  return end.startOf('day').diff(start.startOf('day'), 'day') + 1;
}

export function toAuditCriteria({ range, ...filters }: AuditFilterValues): AuditCriteria {
  return { ...filters, ...rangeToInstants(range) };
}

/** The filter bar in words for PDF exports, e.g. "12/11/2026 – 19/11/2026 · Action: auth.login.failed". */
export function describeFilterBar({ range, ...filters }: AuditFilterValues): string {
  const labels: Readonly<Record<string, string>> = { userId: 'User', action: 'Action', entityType: 'Entity type', entityId: 'Entity id', correlationId: 'Correlation id' };
  const parts = Object.entries(filters).filter(([, v]) => typeof v === 'string' && v.trim()).map(([k, v]) => `${labels[k] ?? k}: ${String(v)}`);
  return [`${range[0].format(datePattern())} – ${range[1].format(datePattern())}`, ...parts].join(' · ');
}
