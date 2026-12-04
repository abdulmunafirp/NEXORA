import type { AuthSession, ChangePasswordInput } from '../models/authModels';

/**
 * The authentication contract used by the rest of the application (IdentityAndAuthentication.md §1.13). Only the
 * implementation knows the login mechanism (forms login + JWT bearer + HttpOnly refresh cookie).
 */
export interface AuthService {
  /** Signs in. Rejects with AUTH_FAILED, PASSWORD_CHANGE_REQUIRED or RATE_LIMITED (AppError). */
  login(username: string, password: string): Promise<void>;
  /** Ends the session on the server and in every tab. Never rejects. */
  logout(): Promise<void>;
  /** Obtains a new access token with the refresh cookie (serialised across tabs). Resolves false when the session is gone. */
  refresh(): Promise<boolean>;
  /** Forced change (with username) or voluntary change (signed in). Signs in / keeps the session with the new token. */
  changePassword(input: ChangePasswordInput): Promise<void>;
  /** Switches the active organisation of this session (Q4). */
  switchOrganization(organizationId: string): Promise<void>;
  /** The current access token, refreshed first when it is about to expire; null when signed out. */
  getAccessToken(): Promise<string | null>;
  /** The current session, or null. */
  getSession(): AuthSession | null;
  /** Called whenever the session changes (sign-in, refresh, sign-out). Returns an unsubscribe function. */
  onChange(listener: (session: AuthSession | null) => void): () => void;
  /** Called when the session ended without a user action (refresh failed). Returns an unsubscribe function. */
  onSessionExpired(listener: () => void): () => void;
  /** Reports that the session can no longer be used (e.g. a retried request was still 401). */
  expire(): void;
}
