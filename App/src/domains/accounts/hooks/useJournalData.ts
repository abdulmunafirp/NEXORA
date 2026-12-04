import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { JOURNAL_COLUMNS } from '../components/journals/journalColumns';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { JournalPeriod } from '../models/journalModels';
import { journalService } from '../services/journalService';

/** State of the journal list: server query (default: latest first), the loaded page and the export (`accounts.journal.export`). */
export function useJournalsTable() {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => journalService.search(query, signal), [query]);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const exporter = useTableExport({
    title: 'Journals',
    fileName: 'accounts-journals',
    columns: JOURNAL_COLUMNS,
    fetchRows: () => journalService.export(query),
    criteria: describeCriteria(query, JOURNAL_COLUMNS),
    generatedBy,
    enabled: usePermissions().has(AccountsPermissions.journalExport),
  });
  return { query, setQuery, reset, list, exporter };
}

/** Accounts, branches and parties the journal form offers (loaded once per screen). */
export function useJournalFormData(enabled: boolean) {
  return useAsyncData(async (signal) => {
    if (!enabled) return { accounts: [], branches: [], parties: [] };
    const [accounts, branches, parties] = await Promise.all([journalService.formAccounts(signal), journalService.formBranches(signal), journalService.formParties(signal)]);
    return { accounts, branches, parties };
  }, [enabled]);
}

/** One journal; nothing for a new one. */
export function useJournal(journalId: string | null) {
  return useAsyncData((signal) => (journalId ? journalService.get(journalId, signal) : Promise.resolve(null)), [journalId]);
}

/** Loads the period of a date (journals and vouchers serve it under their own view permission). */
export type PeriodLoader = (date: string, signal?: AbortSignal) => Promise<JournalPeriod>;

/** The period of a date (name and status next to the date field). */
export function useJournalPeriod(date: string | null, load: PeriodLoader = journalService.formPeriod) {
  return useAsyncData((signal) => (date ? load(date, signal) : Promise.resolve(null)), [date, load]);
}

/** GL rows of a posted (or reversed) journal; none before posting. */
export function useJournalGlEntries(journalId: string, posted: boolean) {
  return useAsyncData((signal) => (posted ? journalService.glEntries(journalId, signal) : Promise.resolve([])), [journalId, posted]);
}

/** Defaults of the reverse dialog (date from the company setting, its period, the narration). */
export function useReversalDefaults(journalId: string) {
  return useAsyncData((signal) => journalService.reversalDefaults(journalId, signal), [journalId]);
}
