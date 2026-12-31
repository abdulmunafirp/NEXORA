import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { registerAuthHooks } from '@/shared/api/httpClient';
import type { AuthSession, AuthStatus } from '../models/authModels';
import { authService } from '../services/JwtFormAuthService';
import { AuthContext, type AuthContextValue } from './authContext';

// The HTTP client asks the authentication domain for tokens and reports 401s; registered once, before any request.
registerAuthHooks({
  getAccessToken: () => authService.getAccessToken(),
  refreshAfterUnauthorized: () => authService.refresh(),
  onSessionExpired: () => authService.expire(),
});

interface AuthState {
  readonly status: AuthStatus;
  readonly session: AuthSession | null;
  readonly sessionExpired: boolean;
  readonly signedOut: boolean;
}

const INITIAL_STATE: AuthState = { status: 'initializing', session: null, sessionExpired: false, signedOut: false };

/** Keeps the React state in step with the service and restores the session silently on page load (§1.13). */
function useAuthState(): AuthState {
  const [state, setState] = useState<AuthState>(INITIAL_STATE);
  useEffect(() => {
    const stopChange = authService.onChange((session) =>
      setState((current) => ({ status: session ? 'authenticated' : 'anonymous', session, sessionExpired: !session && current.sessionExpired, signedOut: !session && current.signedOut })));
    const stopExpired = authService.onSessionExpired(() => setState({ status: 'anonymous', session: null, sessionExpired: true, signedOut: false }));
    const stopSignedOut = authService.onSignedOut(() => setState((current) => ({ ...current, signedOut: true })));
    void authService.refresh().then((restored) => {
      if (!restored) {
        setState((current) => (current.status === 'initializing' ? { ...current, status: 'anonymous' } : current));
      }
    });
    return () => {
      stopChange();
      stopExpired();
      stopSignedOut();
    };
  }, []);
  return state;
}

/** Provides {@link AuthContext} to the application. */
export function AuthProvider({ children }: { readonly children: ReactNode }) {
  const state = useAuthState();
  const value = useMemo<AuthContextValue>(() => ({
    ...state,
    login: (username, password, rememberMe) => authService.login(username, password, rememberMe),
    logout: () => authService.logout(),
    changePassword: (input) => authService.changePassword(input),
    switchOrganization: (organizationId) => authService.switchOrganization(organizationId),
  }), [state]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
