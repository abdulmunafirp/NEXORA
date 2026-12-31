import { logger } from '@/shared/logging/logger';
import { toSession } from '../models/accessToken';
import type { AuthSession, ChangePasswordInput, TokenResponseDto } from '../models/authModels';
import * as authApi from './authApi';
import type { AuthService } from './AuthService';
import { createLogoutChannel, withRefreshLock } from './refreshCoordinator';

/** Refresh this long before the access token expires (IdentityAndAuthentication.md §1.7). */
const REFRESH_AHEAD_MS = 60_000;

type Listener<T> = (value: T) => void;

/**
 * Forms login + JWT bearer implementation of {@link AuthService}. The access token lives only in this object's memory;
 * the refresh token is an HttpOnly cookie the browser sends to /api/auth/* only. Refreshes are proactive (60 s before
 * expiry), de-duplicated within the tab and serialised across tabs.
 */
export class JwtFormAuthService implements AuthService {
  private session: AuthSession | null = null;
  private inflightRefresh: Promise<boolean> | null = null;
  private refreshTimer: ReturnType<typeof setTimeout> | undefined;
  private readonly changeListeners = new Set<Listener<AuthSession | null>>();
  private readonly expiredListeners = new Set<Listener<void>>();
  private readonly signedOutListeners = new Set<Listener<void>>();
  private readonly logoutChannel = createLogoutChannel();

  constructor() {
    this.logoutChannel.onLogout(() => this.endSession());
  }

  async login(username: string, password: string, rememberMe: boolean): Promise<void> {
    this.accept(await authApi.login(username, password, rememberMe));
  }

  async logout(): Promise<void> {
    try {
      await authApi.logout();
    } catch (error) {
      logger.warn('Logout request failed; the local session is cleared anyway.', { error: String(error) });
    }
    this.endSession();
    this.logoutChannel.announceLogout();
  }

  refresh(): Promise<boolean> {
    this.inflightRefresh ??= withRefreshLock(() => this.performRefresh()).finally(() => {
      this.inflightRefresh = null;
    });
    return this.inflightRefresh;
  }

  async changePassword(input: ChangePasswordInput): Promise<void> {
    const voluntary = !input.username;
    const response = await authApi.changePassword(input, voluntary ? await this.getAccessToken() : null);
    if (response) {
      this.accept(response);
      return;
    }
    this.setSession(null);
  }

  async switchOrganization(organizationId: string): Promise<void> {
    const token = await this.getAccessToken();
    if (!token) {
      throw new Error('Not signed in.');
    }
    this.accept(await authApi.switchOrganization(organizationId, token));
  }

  async getAccessToken(): Promise<string | null> {
    if (this.session && this.session.claims.expiresAt - Date.now() < REFRESH_AHEAD_MS) {
      await this.refresh();
    }
    return this.session?.accessToken ?? null;
  }

  getSession(): AuthSession | null {
    return this.session;
  }

  onChange(listener: Listener<AuthSession | null>): () => void {
    this.changeListeners.add(listener);
    return () => this.changeListeners.delete(listener);
  }

  onSessionExpired(listener: Listener<void>): () => void {
    this.expiredListeners.add(listener);
    return () => this.expiredListeners.delete(listener);
  }

  onSignedOut(listener: Listener<void>): () => void {
    this.signedOutListeners.add(listener);
    return () => this.signedOutListeners.delete(listener);
  }

  /** A failed refresh has already cleared the session, so listeners are told even when no session is left. */
  expire(): void {
    if (this.session) {
      this.setSession(null);
    }
    this.expiredListeners.forEach((listener) => listener());
  }

  /** Clears the session after a sign-out; listeners hear the reason first. */
  private endSession(): void {
    this.signedOutListeners.forEach((listener) => listener());
    this.setSession(null);
  }

  private async performRefresh(): Promise<boolean> {
    try {
      this.accept(await authApi.refresh());
      return true;
    } catch {
      this.setSession(null);
      return false;
    }
  }

  private accept(response: TokenResponseDto): void {
    const session = toSession(response);
    if (!session) {
      throw new Error('The access token in the response could not be read.');
    }
    this.setSession(session);
  }

  private setSession(session: AuthSession | null): void {
    this.session = session;
    this.scheduleRefresh();
    this.changeListeners.forEach((listener) => listener(session));
  }

  private scheduleRefresh(): void {
    clearTimeout(this.refreshTimer);
    if (!this.session) {
      return;
    }
    const delay = Math.max(0, this.session.claims.expiresAt - Date.now() - REFRESH_AHEAD_MS);
    this.refreshTimer = setTimeout(() => void this.refreshOrExpire(), delay);
  }

  private async refreshOrExpire(): Promise<void> {
    const hadSession = this.session !== null;
    if (!(await this.refresh()) && hadSession) {
      this.expiredListeners.forEach((listener) => listener());
    }
  }
}

/** The application-wide instance (one per tab). */
export const authService: AuthService = new JwtFormAuthService();
