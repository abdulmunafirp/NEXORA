import { createContext, useContext } from 'react';
import type { MenuNode, PermissionsStatus } from '../models/permissionModels';

/** The signed-in user's permissions in the active organisation (UI hints only; the server enforces). */
export interface PermissionsContextValue {
  readonly status: PermissionsStatus;
  readonly error: unknown;
  readonly menu: readonly MenuNode[];
  /** True when the user holds the permission; always false until the permissions are loaded. */
  readonly has: (permission: string) => boolean;
  readonly reload: () => Promise<void>;
}

export const PermissionsContext = createContext<PermissionsContextValue | null>(null);

/** Permissions of the signed-in user; must be used below the permissions provider. */
export function usePermissions(): PermissionsContextValue {
  const value = useContext(PermissionsContext);
  if (!value) {
    throw new Error('usePermissions must be used inside PermissionsProvider.');
  }
  return value;
}
