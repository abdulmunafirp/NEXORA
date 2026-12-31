import { AccountsPermissions } from '@/domains/accounts/models/accountsPermissions';
import { journalService } from '@/domains/accounts/services/journalService';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { partyMasterColumns } from '../components/partyMasterColumns';
import { sidePermission } from '../models/mastersPermissions';
import type { PartySide } from '../models/partyMasterModels';
import { partyMasterService } from '../services/partyMasterService';
import { partyMigrationService } from '../services/partyMigrationService';

const EXPORT_TITLE: Readonly<Record<PartySide, { readonly title: string; readonly fileName: string }>> = {
  Customer: { title: 'Customers', fileName: 'masters-customers' },
  Supplier: { title: 'Suppliers and karigars', fileName: 'masters-suppliers' },
};

/** State of one side's party list: server query, the loaded page and the export (tax ids masked). */
export function usePartyMasterTable(side: PartySide) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => partyMasterService.search(side, query, signal), [side, query]);
  const columns = partyMasterColumns(side);
  const exporter = useTableExport({
    ...EXPORT_TITLE[side],
    columns,
    fetchRows: () => partyMasterService.export(side, query),
    criteria: describeCriteria(query, columns),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(sidePermission(side, 'export')),
  });
  return { query, setQuery, reset, list, exporter, columns };
}

/** One party; nothing for a new one. */
export function usePartyMaster(partyId: string | null) {
  return useAsyncData((signal) => (partyId ? partyMasterService.get(partyId, signal) : Promise.resolve(null)), [partyId]);
}

/** Control accounts, address types, KYC types, tax regions and the code mode of the party form. */
export function usePartyFormOptions() {
  return useAsyncData((signal) => partyMasterService.formOptions(signal), []);
}

/** Whether the party is used (the code is locked); nothing for a new party. */
export function usePartyUsage(partyId: string | null) {
  return useAsyncData((signal) => (partyId ? partyMasterService.usage(partyId, signal) : Promise.resolve(null)), [partyId]);
}

/** Whether the session's company is maintained by the Party service yet. */
export function usePartyMasterMode() {
  return useAsyncData((signal) => partyMigrationService.mode(signal), []);
}

/** KYC records and the KYC status of a party. */
export function usePartyKyc(partyId: string) {
  return useAsyncData(async (signal) => {
    const [records, status] = await Promise.all([partyMasterService.kyc(partyId, signal), partyMasterService.kycStatus(partyId, signal)]);
    return { records, status };
  }, [partyId]);
}

/**
 * Branches of the company for the branch restriction and the walk-in branch, read from the journal form branches (the
 * Engine's data-scoped list, `accounts.journal.view`); null when the user may not list them.
 */
export function usePartyBranches() {
  const enabled = usePermissions().has(AccountsPermissions.journalView);
  return useAsyncData((signal) => (enabled ? journalService.formBranches(signal) : Promise.resolve(null)), [enabled]);
}
