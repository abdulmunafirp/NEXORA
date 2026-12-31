import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { accountKindOf, type AdvanceMode, type SalesBankAccount } from '../models/salesModels';
import { salesFormService } from '../services/salesService';

/** The bank and cash accounts of the branch (Accounting Engine, numbers masked). */
export function useBranchAccounts(unitId: string | null | undefined) {
  const { state } = useAsyncData(
    (signal) => (unitId ? salesFormService.bankAccounts(unitId, signal) : Promise.resolve<SalesBankAccount[]>([])), [unitId]);
  return { accounts: state.data ?? [], loading: state.phase === 'loading' };
}

/** Accounts a mode may use, as Select options: cash to a cash account, the other modes to a bank account. */
export function accountOptions(accounts: readonly SalesBankAccount[], mode: AdvanceMode | null | undefined) {
  return accounts
    .filter((a) => a.kind === accountKindOf(mode))
    .map((a) => ({ value: a.id, label: a.maskedNumber ? `${a.name} ${a.maskedNumber}` : a.name }));
}
