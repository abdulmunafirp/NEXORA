import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { openingService } from '../services/openingService';

/** The opening journal and its form data (balance-sheet accounts, branches, parties) in one load. */
export function useOpeningBalances() {
  return useAsyncData(async (signal) => {
    const [opening, accounts, branches, parties] = await Promise.all([
      openingService.get(signal), openingService.formAccounts(signal), openingService.formBranches(signal), openingService.formParties(signal),
    ]);
    return { opening, accounts, branches, parties };
  }, []);
}

export type OpeningData = NonNullable<ReturnType<typeof useOpeningBalances>['state']['data']>;
