import { createContext, useContext } from 'react';
import type { DisplayPreferences } from './dateFormat';

/** The loaded display preferences and a reload (after a settings change). Components that format dates subscribe to it. */
export interface DisplayPreferencesContextValue {
  readonly preferences: DisplayPreferences;
  readonly reload: () => Promise<void>;
}

export const DisplayPreferencesContext = createContext<DisplayPreferencesContextValue | null>(null);

/** Display preferences; outside the provider (e.g. the sign-in page) the defaults and a no-op reload. */
export function useDisplayPreferences(): DisplayPreferencesContextValue | null {
  return useContext(DisplayPreferencesContext);
}
