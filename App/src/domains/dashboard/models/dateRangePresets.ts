import dayjs, { type Dayjs } from 'dayjs';

/**
 * Date-range presets of the dashboard (ManagementDashboard.md §1.1). Pure functions: weeks start on Monday (ISO 8601),
 * quarters and years follow the company's financial calendar, "This …" presets end today, and no range ends after today.
 */
export type RangePreset = 'today' | 'yesterday' | 'thisWeek' | 'lastWeek' | 'thisMonth' | 'lastMonth' | 'thisQuarter' | 'thisYear' | 'lastYear' | 'custom';

export const DEFAULT_PRESET: RangePreset = 'thisYear';

export const PRESET_LABELS: Readonly<Record<RangePreset, string>> = {
  today: 'Today',
  yesterday: 'Yesterday',
  thisWeek: 'This week',
  lastWeek: 'Last week',
  thisMonth: 'This month',
  lastMonth: 'Last month',
  thisQuarter: 'This quarter',
  thisYear: 'This financial year',
  lastYear: 'Last financial year',
  custom: 'Custom range',
};

export const PRESETS = Object.keys(PRESET_LABELS) as readonly RangePreset[];

export function isPreset(value: string | null | undefined): value is RangePreset {
  return value !== null && value !== undefined && (PRESETS as readonly string[]).includes(value);
}

export interface FinancialYearSpan {
  readonly startDate: string;
  readonly endDate: string;
}

export interface DateRange {
  readonly from: string;
  readonly to: string;
}

const FORMAT = 'YYYY-MM-DD';
const iso = (d: Dayjs) => d.format(FORMAT);
const range = (from: Dayjs, to: Dayjs): DateRange => ({ from: iso(from), to: iso(to) });

/** Monday of the week of <paramref name="day"/>. */
const monday = (day: Dayjs) => day.subtract((day.day() + 6) % 7, 'day');

/** The financial year containing today, if the calendar has one. */
export function currentYear(years: readonly FinancialYearSpan[], today: Dayjs = dayjs()): FinancialYearSpan | undefined {
  const now = iso(today);
  return years.find((y) => y.startDate <= now && y.endDate >= now);
}

function previousYear(years: readonly FinancialYearSpan[], today: Dayjs): FinancialYearSpan | undefined {
  const current = currentYear(years, today);
  if (!current) return undefined;
  return [...years].filter((y) => y.endDate < current.startDate).sort((a, b) => b.endDate.localeCompare(a.endDate))[0];
}

/** The 3-month block of the financial year that contains today (quarter 1 starts with the year). */
function quarter(year: FinancialYearSpan, today: Dayjs): DateRange {
  const start = dayjs(year.startDate);
  const months = today.diff(start, 'month');
  return range(start.add(Math.floor(months / 3) * 3, 'month'), today);
}

type Resolver = (today: Dayjs, years: readonly FinancialYearSpan[]) => DateRange | null;

const RESOLVERS: Readonly<Record<Exclude<RangePreset, 'custom'>, Resolver>> = {
  today: (t) => range(t, t),
  yesterday: (t) => range(t.subtract(1, 'day'), t.subtract(1, 'day')),
  thisWeek: (t) => range(monday(t), t),
  lastWeek: (t) => range(monday(t).subtract(7, 'day'), monday(t).subtract(1, 'day')),
  thisMonth: (t) => range(t.startOf('month'), t),
  lastMonth: (t) => range(t.subtract(1, 'month').startOf('month'), t.subtract(1, 'month').endOf('month')),
  thisQuarter: (t, y) => {
    const year = currentYear(y, t);
    return year ? quarter(year, t) : null;
  },
  thisYear: (t, y) => {
    const year = currentYear(y, t);
    return year ? range(dayjs(year.startDate), t) : null;
  },
  lastYear: (t, y) => {
    const year = previousYear(y, t);
    return year ? { from: year.startDate, to: year.endDate } : null;
  },
};

/** The dates of a preset; null when the calendar cannot answer it (no financial year containing today) or for Custom. */
export function resolvePreset(preset: RangePreset, years: readonly FinancialYearSpan[], today: Dayjs = dayjs()): DateRange | null {
  return preset === 'custom' ? null : RESOLVERS[preset](today.startOf('day'), years);
}

/** Presets the calendar can answer (Custom always). */
export function availablePresets(years: readonly FinancialYearSpan[], today: Dayjs = dayjs()): readonly RangePreset[] {
  return PRESETS.filter((p) => p === 'custom' || resolvePreset(p, years, today) !== null);
}

export const todayIso = (): string => iso(dayjs());
