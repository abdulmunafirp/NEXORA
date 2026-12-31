import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { paymentFormService, paymentService } from '../services/paymentService';

/** The payment (none when new) and the modal's options. */
export function usePaymentModalData(paymentId: string | null) {
  const payment = useAsyncData((signal) => (paymentId ? paymentService.get(paymentId, signal) : Promise.resolve(null)), [paymentId]);
  const options = useAsyncData((signal) => paymentFormService.options(signal), []);
  return { payment, options };
}

/** The bank / cash accounts of the branch and the supplier's open items (Accounting Engine through Purchasing). */
export function usePaymentSources(unitId: string | null, partyId: string | null, date: string | null) {
  const accounts = useAsyncData((signal) => (unitId ? paymentFormService.bankAccounts(unitId, signal) : Promise.resolve([])), [unitId]);
  const openItems = useAsyncData(
    (signal) => (unitId && partyId ? paymentFormService.openItems(partyId, unitId, date, signal) : Promise.resolve(null)), [unitId, partyId, date]);
  return { accounts, openItems };
}
