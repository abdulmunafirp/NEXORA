import { useCallback, useEffect, useState } from 'react';
import { logger } from '@/shared/logging/logger';
import { IdentityProvisioningPolling, type IdentityUserStatus } from '../models/userModels';
import { identityAdminService } from '../services/userService';

interface ProvisionedIdentity {
  /** The latest credential state (re-read while the login account is being created). */
  readonly identity: IdentityUserStatus;
  /** True when the account was still not ready after the maximum wait; `retry` starts another round. */
  readonly timedOut: boolean;
  readonly retry: () => void;
}

/**
 * Re-reads the Identity status every `intervalMs` (up to `maxWaitMs`) while the user's login account is not provisioned,
 * so the Reset Password action enables as soon as the account exists, without a page reload.
 */
export function useProvisionedIdentity(userId: string, loaded: IdentityUserStatus): ProvisionedIdentity {
  const [polled, setPolled] = useState<IdentityUserStatus | null>(null);
  const [timedOut, setTimedOut] = useState(false);
  const [round, setRound] = useState(0);
  const identity = !loaded.provisioned && polled?.userId === userId ? polled : loaded;
  useEffect(() => {
    if (identity.provisioned) return undefined;
    return watchProvisioning(userId, setPolled, () => setTimedOut(true));
  }, [userId, identity.provisioned, round]);
  const retry = useCallback(() => {
    setTimedOut(false);
    setRound((r) => r + 1);
  }, []);
  return { identity, timedOut, retry };
}

/** Polls until provisioned, aborted or out of time; returns the cleanup. */
function watchProvisioning(userId: string, onStatus: (status: IdentityUserStatus) => void, onTimeout: () => void): () => void {
  const controller = new AbortController();
  const deadline = Date.now() + IdentityProvisioningPolling.maxWaitMs;
  const timer = window.setInterval(() => {
    if (Date.now() > deadline) {
      window.clearInterval(timer);
      onTimeout();
      return;
    }
    identityAdminService.status(userId, controller.signal)
      .then((status) => { if (status.provisioned) onStatus(status); })
      .catch((error: unknown) => { if (!controller.signal.aborted) logger.warn('Identity status re-read failed', { error }); });
  }, IdentityProvisioningPolling.intervalMs);
  return () => {
    window.clearInterval(timer);
    controller.abort();
  };
}
