import type { ReactNode } from 'react';
import type { PagedResult } from '@/shared/api/apiTypes';
import { DataTable, type DataColumn, type TableExportControl, type TableQuery } from '@/shared/components/data-table';
import type { UserListItem } from '../models/userModels';

interface UserTableProps {
  /** Data columns plus the row-action column (see useUserRowActions). */
  readonly columns: readonly DataColumn<UserListItem>[];
  readonly page: PagedResult<UserListItem> | undefined;
  readonly loading: boolean;
  readonly query: TableQuery;
  readonly onQueryChange: (query: TableQuery) => void;
  readonly onReset: () => void;
  readonly onOpen: (id: string) => void;
  readonly exporter: TableExportControl | undefined;
  readonly toolbarExtra?: ReactNode;
}

/** Searchable, sortable, paged user list (UserManagement.md §1.6), sorted and filtered by the server. Click a row to open the user. */
export function UserTable({ onOpen, ...table }: UserTableProps) {
  return (
    <DataTable<UserListItem> {...table} rowKey={(u) => u.id} onRowClick={(u) => onOpen(u.id)}
      searchPlaceholder="Search username, name or email" scrollX={1022} />
  );
}
