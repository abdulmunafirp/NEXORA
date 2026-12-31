import dayjs from 'dayjs';
import { many, single, toSearch, type ReportParams } from './reportParams';
import type { ReportForm } from './reportModels';

/**
 * Account Ledger URL for an account of a statement / Trial Balance (W3): the same period range or, for an as-of report, the
 * financial year up to that date; the same branches. "Back" returns to the report (its parameters are in the URL).
 */
export function accountLedgerUrl(form: ReportForm, params: ReportParams, accountId: string): string {
  const next: Record<string, string | readonly string[]> = { accountId };
  const periodFrom = single(params, 'periodFrom');
  const periodTo = single(params, 'periodTo');
  const asOf = single(params, 'asOf');
  if (periodFrom && periodTo) {
    next.periodFrom = periodFrom;
    next.periodTo = periodTo;
  } else if (asOf) {
    const year = form.years.find((y) => y.startDate <= asOf && y.endDate >= asOf);
    next.from = year?.startDate ?? asOf;
    next.to = asOf;
  } else if (single(params, 'from') && single(params, 'to')) {
    next.from = single(params, 'from') ?? '';
    next.to = single(params, 'to') ?? '';
  }
  const units = many(params, 'unitIds');
  if (units.length > 0) next.unitIds = units;
  return `/reports/account-ledger?${toSearch(next)}`;
}

/** The default period range: the period of today (or the latest one). */
export function defaultPeriods(form: ReportForm): ReportParams {
  return form.defaultPeriodId ? { periodFrom: form.defaultPeriodId, periodTo: form.defaultPeriodId } : {};
}

const today = () => new Date().toISOString().slice(0, 10);

/** The default date range: the dates of the default period. */
export function defaultDates(form: ReportForm): ReportParams {
  const period = form.periods.find((p) => p.id === form.defaultPeriodId);
  return period ? { from: period.startDate, to: period.endDate } : {};
}

/** Dates of the operational reports: the default period, or this month up to today while the company has no financial periods. */
export function defaultOperationalDates(form: ReportForm): ReportParams {
  const now = dayjs();
  return { from: now.startOf('month').format('YYYY-MM-DD'), to: now.format('YYYY-MM-DD'), ...defaultDates(form) };
}

/** Year to date: the start of the financial year of today (or of the default period) up to today. */
export function defaultYearToDate(form: ReportForm): ReportParams {
  const now = today();
  const year = form.years.find((y) => y.startDate <= now && y.endDate >= now) ?? form.years.find((y) => form.periods.some((p) => p.id === form.defaultPeriodId && p.yearId === y.id));
  return year ? { from: year.startDate, to: now < year.endDate ? now : year.endDate } : {};
}

/** Today as the ageing date. */
export const defaultToday = (): ReportParams => ({ asOf: today() });

/**
 * Party statement URL for an ageing row (C6 plan §2.5 "party row → statement"): from the start of the financial year of the
 * ageing date to that date, same branches.
 */
export function partyStatementUrl(form: ReportForm, route: string, partyId: string, asOf: string, unitIds: readonly string[]): string {
  const year = form.years.find((y) => y.startDate <= asOf && y.endDate >= asOf);
  const next: Record<string, string | readonly string[]> = { partyId, from: year?.startDate ?? asOf, to: asOf };
  if (unitIds.length > 0) next.unitIds = unitIds;
  return `${route}?${toSearch(next)}`;
}

/** The default as-of date: the end of the default period, or today when it ends later. */
export function defaultAsOf(form: ReportForm): ReportParams {
  const now = today();
  const period = form.periods.find((p) => p.id === form.defaultPeriodId);
  return { asOf: period && period.endDate < now ? period.endDate : now };
}
