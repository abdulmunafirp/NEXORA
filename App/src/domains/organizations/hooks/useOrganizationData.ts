import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { organizationService } from '../services/organizationService';

/** The full organisation tree (including inactive units). */
export function useOrganizationTree() {
  return useAsyncData((signal) => organizationService.tree(signal), []);
}

/** One organisation unit; nothing is loaded while no unit is selected. */
export function useOrganizationUnit(id: string | null) {
  return useAsyncData((signal) => (id ? organizationService.get(id, signal) : Promise.resolve(null)), [id]);
}

/** Address types offered for a unit's addresses. */
export function useAddressTypes() {
  return useAsyncData((signal) => organizationService.addressTypes(signal), []);
}

/** Unit types and active currencies, needed by the forms. */
export function useOrganizationReferenceData() {
  return useAsyncData(async (signal) => {
    const [types, currencies] = await Promise.all([organizationService.types(signal), organizationService.currencies(signal)]);
    return { types, currencies };
  }, []);
}
