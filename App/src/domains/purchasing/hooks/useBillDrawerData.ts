import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { billFormService, billService } from '../services/purchasingService';

/** The bill (none when new), the drawer's options and the receiving locations of the chosen branch. */
export function useBillDrawerData(billId: string | null, unitId: string | null | undefined) {
  const bill = useAsyncData((signal) => (billId ? billService.get(billId, signal) : Promise.resolve(null)), [billId]);
  const options = useAsyncData((signal) => billFormService.options(signal), []);
  const locations = useAsyncData((signal) => (unitId ? billFormService.locations(unitId, signal) : Promise.resolve([])), [unitId]);
  return { bill, options, locations };
}
