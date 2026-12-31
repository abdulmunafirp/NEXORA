import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { PAYMENT_COLUMNS } from '../components/paymentColumns';
import { PaymentPermissions } from '../models/paymentModels';
import { paymentService } from '../services/paymentService';

/** The server-paged payment list with its audited export (purchasing.payment.export); `version` reloads it after a change. */
export function usePaymentsTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => paymentService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Supplier payments', fileName: 'purchasing-supplier-payments', columns: PAYMENT_COLUMNS,
    fetchRows: () => paymentService.export(query),
    criteria: describeCriteria(query, PAYMENT_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(PaymentPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}
