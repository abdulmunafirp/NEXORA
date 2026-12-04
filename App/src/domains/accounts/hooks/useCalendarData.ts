import { useEffect } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { YEAR_CLOSING_POLL_MS } from '../models/calendarModels';
import { calendarService } from '../services/calendarService';

/** Financial years of the active company, latest first. */
export function useFinancialYears(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? calendarService.years(signal) : Promise.resolve([])), [enabled]);
}

/** The twelve periods of a year; nothing while no year is selected. */
export function useYearPeriods(yearId: string | null) {
  return useAsyncData((signal) => (yearId ? calendarService.periods(yearId, signal) : Promise.resolve([])), [yearId]);
}

/** Status history of a period, newest first. */
export function usePeriodHistory(periodId: string) {
  return useAsyncData((signal) => calendarService.history(periodId, signal), [periodId]);
}

/** The close checklist of a year (YearEndClosing.md §1.1), loaded when the dialog opens. */
export function useYearCloseChecklist(yearId: string) {
  return useAsyncData((signal) => calendarService.closeChecklist(yearId, signal), [yearId]);
}

/** Reloads the years every few seconds while one of them is Closing; stops once none is (or on unmount). */
export function useClosingRefresh(closing: boolean, reload: () => Promise<void>) {
  useEffect(() => {
    if (!closing) return undefined;
    const timer = window.setInterval(() => void reload(), YEAR_CLOSING_POLL_MS);
    return () => window.clearInterval(timer);
  }, [closing, reload]);
}
