import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { voucherColumns } from '../components/vouchers/voucherColumns';
import { AccountsPermissions } from '../models/accountsPermissions';
import { VOUCHER_TYPE_LABEL, type VoucherType } from '../models/voucherModels';
import { voucherService } from '../services/voucherService';

/** State of one voucher tab: server query of that type, the page and the export (`accounts.voucher.export`). */
export function useVouchersTable(type: VoucherType) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => voucherService.search(type, query, signal), [type, query]);
  const columns = voucherColumns(type);
  const exporter = useTableExport({
    title: `${VOUCHER_TYPE_LABEL[type]} vouchers`,
    fileName: `accounts-vouchers-${type.toLowerCase()}`,
    columns,
    fetchRows: () => voucherService.export(type, query),
    criteria: describeCriteria(query, columns),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(AccountsPermissions.voucherExport),
  });
  return { query, setQuery, reset, list, exporter, columns };
}

/** Accounts, branches, parties and bank / cash accounts the voucher form offers (once per screen). */
export function useVoucherFormData(enabled: boolean) {
  return useAsyncData(async (signal) => {
    if (!enabled) return { accounts: [], branches: [], parties: [], bankAccounts: [] };
    const [accounts, branches, parties, bankAccounts] = await Promise.all([
      voucherService.formAccounts(signal), voucherService.formBranches(signal), voucherService.formParties(signal), voucherService.formBankAccounts(signal),
    ]);
    return { accounts, branches, parties, bankAccounts };
  }, [enabled]);
}

export type VoucherFormData = NonNullable<ReturnType<typeof useVoucherFormData>['state']['data']>;

/** One voucher; nothing for a new one. */
export function useVoucher(voucherId: string | null) {
  return useAsyncData((signal) => (voucherId ? voucherService.get(voucherId, signal) : Promise.resolve(null)), [voucherId]);
}
