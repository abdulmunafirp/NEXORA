import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { ACCOUNT_COLUMNS } from '../components/chart/accountColumns';
import { AccountsPermissions } from '../models/accountsPermissions';
import { chartService } from '../services/chartService';

/**
 * State of the ledger account list (ChartOfAccounts.md §1.7): server query (search, filters, sort), the loaded page and
 * the export (shown with `accounts.coa.export`; PDF through the shared exporter, export key `accounts-chart`).
 */
export function useAccountsTable() {
  const { query, setQuery, reset } = useTableQuery({ sort: { field: 'code', direction: 'asc' } });
  const list = useAsyncData((signal) => chartService.accounts(query, signal), [query]);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const exporter = useTableExport({
    title: 'Chart of accounts',
    fileName: 'accounts-chart',
    columns: ACCOUNT_COLUMNS,
    fetchRows: () => chartService.exportAccounts(query),
    criteria: describeCriteria(query, ACCOUNT_COLUMNS),
    generatedBy,
    enabled: usePermissions().has(AccountsPermissions.coaExport),
  });
  return { query, setQuery, reset, list, exporter };
}
