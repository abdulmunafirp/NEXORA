import { useAuth } from '@/domains/authentication/hooks/authContext';
import type { TableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { profileService } from '../services/profileService';

/** The signed-in user's profile; reloaded for another user or after an organisation switch (the active organisation changes). */
export function useMyProfile() {
  const { session } = useAuth();
  const key = session ? `${session.claims.userId}:${session.claims.organizationId}` : null;
  return useAsyncData((signal) => (key ? profileService.get(signal) : Promise.resolve(null)), [key]);
}

/** One page of the own login history for the table query. */
export function useMyLoginHistory(query: TableQuery) {
  return useAsyncData((signal) => profileService.loginHistory(query, signal), [query]);
}
