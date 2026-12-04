const REFRESH_LOCK = 'nexora-auth-refresh';
const CHANNEL_NAME = 'nexora-auth';

/**
 * Runs a refresh under a browser-wide lock (Web Locks API), so two tabs never present the same refresh token, which
 * would trigger reuse detection and end the session (IdentityAndAuthentication.md §1.7). All tabs share the one
 * HttpOnly cookie, so a tab that waited simply refreshes with the already rotated cookie. Falls back to running
 * directly where the API is missing (the in-tab de-duplication in the service still applies).
 */
export function withRefreshLock<T>(work: () => Promise<T>): Promise<T> {
  if (typeof navigator === 'undefined' || !navigator.locks) {
    return work();
  }
  return navigator.locks.request(REFRESH_LOCK, work);
}

/** Cross-tab notification of a logout. Carries no token; each tab only clears its in-memory session. */
export interface LogoutChannel {
  announceLogout(): void;
  onLogout(listener: () => void): void;
}

export function createLogoutChannel(): LogoutChannel {
  if (typeof BroadcastChannel === 'undefined') {
    return { announceLogout: () => undefined, onLogout: () => undefined };
  }
  const channel = new BroadcastChannel(CHANNEL_NAME);
  return {
    announceLogout: () => channel.postMessage({ type: 'logout' }),
    onLogout: (listener) => {
      channel.onmessage = (event: MessageEvent<{ type?: string }>) => {
        if (event.data?.type === 'logout') {
          listener();
        }
      };
    },
  };
}
