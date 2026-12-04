import { useAuth } from '@/domains/authentication/hooks/authContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { settingService } from '../services/settingService';

/** Effective settings of the active organisation (reloaded after an organisation switch). */
export function useEffectiveSettings() {
  const organizationId = useAuth().session?.claims.organizationId ?? null;
  const data = useAsyncData((signal) => (organizationId ? settingService.effective(organizationId, signal) : Promise.resolve(null)), [organizationId]);
  return { ...data, organizationId };
}
