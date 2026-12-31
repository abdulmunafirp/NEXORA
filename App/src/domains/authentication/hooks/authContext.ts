import { createContext, useContext } from 'react';
import type { AuthSession, AuthStatus, ChangePasswordInput } from '../models/authModels';

/** Authentication state and actions for the presentation layer. */
export interface AuthContextValue {
  readonly status: AuthStatus;
  readonly session: AuthSession | null;
  /** True after the session ended without a user action (shown as "Your session has expired."). */
  readonly sessionExpired: boolean;
  /** True after the user signed out, until the next sign-in. */
  readonly signedOut: boolean;
  readonly login: (username: string, password: string, rememberMe: boolean) => Promise<void>;
  readonly logout: () => Promise<void>;
  readonly changePassword: (input: ChangePasswordInput) => Promise<void>;
  /** Switches the session's active organisation; permissions and menu reload with the new token (§1.12). */
  readonly switchOrganization: (organizationId: string) => Promise<void>;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

/** Authentication state; must be used below {@link AuthContext}'s provider. */
export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider.');
  }
  return value;
}
