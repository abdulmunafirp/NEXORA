import { useMemo, type ReactNode } from 'react';
import { useAsyncData, type AsyncData } from '@/shared/hooks/useAsyncData';
import type { EffectivePermissionsDto, PermissionsStatus } from '../models/permissionModels';
import { permissionApi } from '../services/permissionApi';
import { useAuth } from './authContext';
import { PermissionsContext, type PermissionsContextValue } from './permissionsContext';

/**
 * Session key: permissions belong to one user in one organisation; a token refresh keeps the key. A setup session has
 * no organisation and no permissions, so nothing is loaded for it.
 */
function useSessionKey(): string | null {
  const { session } = useAuth();
  return session && !session.claims.setupSession ? `${session.claims.userId}:${session.claims.organizationId}` : null;
}

function statusOf(state: AsyncData<EffectivePermissionsDto | null>): PermissionsStatus {
  if (state.phase === 'loaded') {
    return state.data ? 'loaded' : 'idle';
  }
  return state.phase;
}

/**
 * Loads the effective permissions after sign-in, page reload and organisation switch (RolePermissionManagement.md
 * §1.7); answers of a superseded load are ignored. Provides {@link PermissionsContext}; must be placed inside the
 * authentication provider.
 */
export function PermissionsProvider({ children }: { readonly children: ReactNode }) {
  const sessionKey = useSessionKey();
  const { state, reload } = useAsyncData((signal) => (sessionKey ? permissionApi.mine(signal) : Promise.resolve(null)), [sessionKey]);
  const value = useMemo<PermissionsContextValue>(() => {
    const data = sessionKey ? state.data ?? null : null;
    const granted = new Set(data?.permissions ?? []);
    return {
      status: statusOf(state),
      error: state.phase === 'failed' ? state.error : null,
      menu: data?.menu ?? [],
      has: (key) => granted.has(key),
      reload,
    };
  }, [state, reload, sessionKey]);
  return <PermissionsContext.Provider value={value}>{children}</PermissionsContext.Provider>;
}
