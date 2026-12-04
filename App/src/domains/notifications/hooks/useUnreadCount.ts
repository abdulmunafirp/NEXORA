import { useEffect } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { DEFAULT_POLL_SECONDS } from '../models/notificationModels';
import { onNotificationsChanged } from '../models/notificationEvents';
import { notificationService } from '../services/notificationService';

/**
 * Unread count of the current company (P3-Q11 polling): reloaded every `pollSeconds` (from the answer, setting
 * notification.poll-seconds) while the tab is visible, when the tab becomes visible again, when the company changes and
 * when another screen announces a change.
 */
export function useUnreadCount() {
  const { session } = useAuth();
  const key = `${session?.claims.userId ?? ''}:${session?.claims.organizationId ?? ''}`;
  const { state, reload } = useAsyncData((signal) => notificationService.unreadCount(signal), [key]);
  const seconds = state.data?.pollSeconds ?? DEFAULT_POLL_SECONDS;
  useEffect(() => {
    const tick = () => { if (document.visibilityState === 'visible') void reload(); };
    const timer = window.setInterval(tick, seconds * 1000);
    document.addEventListener('visibilitychange', tick);
    const unsubscribe = onNotificationsChanged(() => void reload());
    return () => { window.clearInterval(timer); document.removeEventListener('visibilitychange', tick); unsubscribe(); };
  }, [seconds, reload]);
  return { count: state.data?.count ?? 0, reload };
}