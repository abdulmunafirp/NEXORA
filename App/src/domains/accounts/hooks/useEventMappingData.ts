import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountsPermissions } from '../models/accountsPermissions';
import { eventService } from '../services/eventService';
import { journalService } from '../services/journalService';

/** The catalogue with completeness, the accounts for fixed targets and – with `accounts.journal.view` – the branches for conditions. */
export function useEventMappingForm() {
  const canSeeBranches = usePermissions().has(AccountsPermissions.journalView);
  return useAsyncData(async (signal) => {
    const [definitions, accounts, branches] = await Promise.all([
      eventService.definitions(signal), eventService.accounts(signal), canSeeBranches ? journalService.formBranches(signal) : Promise.resolve([]),
    ]);
    return { definitions, accounts, branches };
  }, [canSeeBranches]);
}

export type EventMappingForm = NonNullable<ReturnType<typeof useEventMappingForm>['state']['data']>;

/** The rules of one event. */
export function useEventRules(eventCode: string) {
  return useAsyncData((signal) => eventService.mappings(eventCode, signal), [eventCode]);
}
