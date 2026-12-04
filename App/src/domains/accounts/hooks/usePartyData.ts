import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { PARTY_COLUMNS } from '../components/parties/partyColumns';
import { AccountsPermissions } from '../models/accountsPermissions';
import { partyService } from '../services/partyService';

/** State of the party list: server query, the loaded page and the export (`accounts.party.export`, tax ids masked). */
export function usePartiesTable() {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => partyService.search(query, signal), [query]);
  const exporter = useTableExport({
    title: 'Customers and suppliers',
    fileName: 'accounts-parties',
    columns: PARTY_COLUMNS,
    fetchRows: () => partyService.export(query),
    criteria: describeCriteria(query, PARTY_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(AccountsPermissions.partyExport),
  });
  return { query, setQuery, reset, list, exporter };
}

/** One party; nothing for a new one. */
export function useParty(partyId: string | null) {
  return useAsyncData((signal) => (partyId ? partyService.get(partyId, signal) : Promise.resolve(null)), [partyId]);
}

/** Receivable / payable accounts and address types the party form offers. */
export function usePartyFormData() {
  return useAsyncData(async (signal) => {
    const [accounts, addressTypes] = await Promise.all([partyService.controlAccounts(signal), partyService.addressTypes(signal)]);
    return { accounts, addressTypes };
  }, []);
}

export function usePartyLedger(partyId: string, from: string, to: string) {
  return useAsyncData((signal) => partyService.ledger(partyId, from, to, signal), [partyId, from, to]);
}

export function usePartyOpenItems(partyId: string, status: string | null) {
  return useAsyncData((signal) => partyService.openItems(partyId, status, signal), [partyId, status]);
}
