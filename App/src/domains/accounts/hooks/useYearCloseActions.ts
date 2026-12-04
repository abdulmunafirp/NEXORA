import { useCallback, useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { FinancialYear } from '../models/calendarModels';
import { calendarService } from '../services/calendarService';

/**
 * Year-end actions of the Years and periods page (YearEndClosing.md §1.5): the checklist dialog with Close year and the
 * reason dialog of Re-open year. Both answer at once with the year in status Closing; the caller reloads the years.
 */
export function useYearCloseActions(onChanged: () => void) {
  const { run, busy } = useAction();
  const [closing, setClosing] = useState<FinancialYear | null>(null);
  const [reopening, setReopening] = useState<FinancialYear | null>(null);
  const close = useCallback((year: FinancialYear) =>
    void run(() => calendarService.closeYear(year), { success: `${year.code}: close requested. The closing journal is being posted.` })
      .then((result) => { if (result) { setClosing(null); onChanged(); } }), [run, onChanged]);
  const reopen = useCallback((year: FinancialYear, reason: string) =>
    void run(() => calendarService.reopenYear(year, reason), { success: `${year.code}: re-open requested. The closing journal is being reversed.` })
      .then((result) => { if (result) { setReopening(null); onChanged(); } }), [run, onChanged]);
  return { busy, closing, setClosing, reopening, setReopening, close, reopen };
}
