import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAccountsTable } from '../../hooks/useAccountsTable';
import type { LedgerAccount } from '../../models/chartModels';
import { ACCOUNT_COLUMNS } from './accountColumns';

interface AccountListViewProps {
  /** Opens the account in the drawer (row click). */
  readonly onOpen: (account: LedgerAccount) => void;
}

/** List view of the ledger accounts: server search, filters, sort, paging and export (CSV / PDF). */
export function AccountListView({ onOpen }: AccountListViewProps) {
  const { query, setQuery, reset, list, exporter } = useAccountsTable();
  if (list.state.phase === 'failed' && !list.state.data) {
    return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  }
  return (
    <DataTable<LedgerAccount> rowKey={(a) => a.id} columns={ACCOUNT_COLUMNS} page={list.state.data} loading={list.state.phase === 'loading'}
      query={query} onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={onOpen}
      searchPlaceholder="Search code or name" scrollX={980} emptyText="No accounts match." />
  );
}
