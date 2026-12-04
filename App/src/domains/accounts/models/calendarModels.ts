/** Financial calendar models (FinancialPeriods.md §1.4). Accounting dates are `yyyy-MM-dd` strings without time zone. */

export type PeriodStatus = 'Future' | 'Open' | 'SoftClosed' | 'Closed';

export type PeriodAction = 'open' | 'soft-close' | 'close' | 'reopen';

/** Year status (YearEndClosing.md §1.1): Closing while the Engine posts or reverses the closing journal. */
export type FinancialYearStatus = 'Open' | 'Closing' | 'Closed';

export interface FinancialYear {
  readonly id: string;
  readonly code: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly status: FinancialYearStatus;
  readonly futurePeriods: number;
  readonly openPeriods: number;
  readonly softClosedPeriods: number;
  readonly closedPeriods: number;
  readonly rowVersion: number;
  /** Closing journal of the year end; null when nothing had to be closed or the year is not closed. */
  readonly closingJournalId: string | null;
  readonly closingJournalNumber: string | null;
  readonly closedAt: string | null;
  readonly closedBy: string | null;
  /** Reason of the last re-open of the year. */
  readonly reopenReason: string | null;
  readonly pendingRequestKind: 'Close' | 'Reopen' | null;
}

/** Keys of the year close checklist items (YearEndClosing.md §1.1). */
export type YearCloseCheckKey = 'year_open' | 'periods' | 'pending' | 'next_year' | 'retained_earnings' | 'earlier_years';

export interface YearCloseCheckItem {
  readonly key: YearCloseCheckKey;
  readonly label: string;
  readonly passed: boolean;
  readonly message: string;
}

export interface YearCloseChecklist {
  readonly yearId: string;
  readonly code: string;
  readonly status: FinancialYearStatus;
  readonly canClose: boolean;
  readonly items: readonly YearCloseCheckItem[];
}

/** Tag colour and label per year status. */
export const YEAR_STATUS_VIEW: Readonly<Record<FinancialYearStatus, { readonly color: string; readonly label: string }>> = {
  Open: { color: 'success', label: 'Open' },
  Closing: { color: 'processing', label: 'Closing...' },
  Closed: { color: 'error', label: 'Closed' },
};

/** Re-opening a closed year needs a reason of 10-500 characters (server rule year.reason_required). */
export const YEAR_REOPEN_REASON_LIMITS = { min: 10, max: 500 } as const;

/** Interval of the automatic refresh of the years while one of them is Closing. */
export const YEAR_CLOSING_POLL_MS = 3000;

/** True while the Engine works on the close or re-open of any year. */
export const anyYearClosing = (years: readonly FinancialYear[]): boolean => years.some((y) => y.status === 'Closing');

/**
 * The only year that may be re-opened: the latest year that is not Open, provided it is Closed (every later year is
 * still Open and none is Closing).
 */
export function latestClosedYearId(years: readonly FinancialYear[]): string | null {
  const notOpen = years.filter((y) => y.status !== 'Open');
  if (notOpen.length === 0) return null;
  const latest = notOpen.reduce((a, b) => (b.startDate > a.startDate ? b : a));
  return latest.status === 'Closed' ? latest.id : null;
}

export interface FinancialPeriod {
  readonly id: string;
  readonly yearId: string;
  readonly yearCode: string;
  readonly number: number;
  readonly name: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly status: PeriodStatus;
  readonly statusChangedAt: string;
  readonly statusChangedBy: string;
  /** Display name of the user of the last status change (absent in lookups that do not resolve names). */
  readonly statusChangedByName?: string | null;
  readonly rowVersion: number;
}

export interface PeriodStatusChange {
  readonly fromStatus: PeriodStatus;
  readonly toStatus: PeriodStatus;
  readonly reason: string | null;
  readonly changedAt: string;
  readonly changedBy: string;
  readonly changedByName: string | null;
}

export interface CreateYearRequest {
  readonly code: string;
  readonly startDate: string;
}

/** Tag colour and label per period status. */
export const PERIOD_STATUS_VIEW: Readonly<Record<PeriodStatus, { readonly color: string; readonly label: string }>> = {
  Future: { color: 'default', label: 'Future' },
  Open: { color: 'success', label: 'Open' },
  SoftClosed: { color: 'warning', label: 'Soft-closed' },
  Closed: { color: 'error', label: 'Closed' },
};

/** The actions possible from a status (same diagram as the server, FinancialPeriods.md §1.2). */
export const ACTIONS_BY_STATUS: Readonly<Record<PeriodStatus, readonly PeriodAction[]>> = {
  Future: ['open'],
  Open: ['soft-close'],
  SoftClosed: ['open', 'close'],
  Closed: ['reopen'],
};

export const REOPEN_REASON_LIMITS = { min: 5, max: 500 } as const;
