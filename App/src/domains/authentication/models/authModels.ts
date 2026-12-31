/** Token response of /api/auth/login, /refresh, /change-password and /switch-organization (body only; the refresh token is an HttpOnly cookie). */
export interface TokenResponseDto {
  readonly accessToken: string;
  readonly tokenType: string;
  readonly expiresIn: number;
}

/** Claims the UI reads from the access token. The token is validated by the services, never trusted by the UI for security. */
export interface AccessTokenClaims {
  readonly userId: string;
  readonly sessionId: string;
  /** Active organisation; empty only in a setup session. */
  readonly organizationId: string;
  readonly displayName: string;
  /**
   * First-time setup session of the temporary setup account (claim nexora_setup, no organisation). It can only use
   * the setup page; every other API refuses its token, so nothing else is loaded for it.
   */
  readonly setupSession: boolean;
  /** Expiry as epoch milliseconds. */
  readonly expiresAt: number;
}

/** The signed-in session, held in memory only (never in localStorage, sessionStorage or a readable cookie). */
export interface AuthSession {
  readonly accessToken: string;
  readonly claims: AccessTokenClaims;
}

/** Forced change (username, unauthenticated) or voluntary change (no username, bearer token). */
export interface ChangePasswordInput {
  readonly username?: string;
  /** Forced change only: keep the sign-in that follows, as ticked on the login page. */
  readonly rememberMe?: boolean;
  readonly currentPassword: string;
  readonly newPassword: string;
  readonly confirmPassword: string;
}

/** Error codes of the authentication endpoints (IdentityAndAuthentication.md §1.4–§1.8, §1.12). */
export const AuthErrorCodes = {
  authFailed: 'AUTH_FAILED',
  passwordChangeRequired: 'PASSWORD_CHANGE_REQUIRED',
  passwordPolicy: 'PASSWORD_POLICY',
  sessionExpired: 'SESSION_EXPIRED',
  rateLimited: 'RATE_LIMITED',
  csrfRejected: 'CSRF_REJECTED',
  organizationNotAssigned: 'ORGANIZATION_NOT_ASSIGNED',
} as const;

/** Lifecycle of the authentication state in the UI. */
export type AuthStatus = 'initializing' | 'authenticated' | 'anonymous';
