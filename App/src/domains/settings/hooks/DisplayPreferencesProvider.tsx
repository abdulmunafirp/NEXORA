import { useMemo, type ReactNode } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { displayPreferences, setDisplayPreferences } from '@/shared/formatting/dateFormat';
import { DisplayPreferencesContext, type DisplayPreferencesContextValue } from '@/shared/formatting/displayPreferencesContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { settingService } from '../services/settingService';

/**
 * Loads the active organisation's date format and time zone after sign-in, page reload and every organisation switch
 * (next_step.md R5) and applies them to the shared date formatters. Must be inside the authentication provider.
 */
export function DisplayPreferencesProvider({ children }: { readonly children: ReactNode }) {
  const { session } = useAuth();
  // A setup session has no organisation (and its token is refused here): the defaults apply.
  const key = session && !session.claims.setupSession ? `${session.claims.userId}:${session.claims.organizationId}` : null;
  const { state, reload } = useAsyncData(async (signal) => {
    if (!key) return null;
    const loaded = await settingService.display(signal);
    setDisplayPreferences(loaded);
    return loaded;
  }, [key]);
  const value = useMemo<DisplayPreferencesContextValue>(
    () => ({ preferences: state.data ?? displayPreferences(), reload }),
    [state.data, reload],
  );
  return <DisplayPreferencesContext.Provider value={value}>{children}</DisplayPreferencesContext.Provider>;
}
