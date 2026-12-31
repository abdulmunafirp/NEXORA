import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { BILL_COLUMNS } from '../components/billColumns';
import { PurchasingPermissions } from '../models/purchasingModels';
import { billService } from '../services/purchasingService';

/** The server-paged bill list with its audited export (purchasing.bill.export); `version` reloads it after a change. */
export function useBillsTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => billService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Supplier bills', fileName: 'purchasing-supplier-bills', columns: BILL_COLUMNS,
    fetchRows: () => billService.export(query),
    criteria: describeCriteria(query, BILL_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(PurchasingPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}
