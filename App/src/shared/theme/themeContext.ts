import { createContext, useContext, useLayoutEffect } from 'react';

/** Classic: navy on blue-grey with the sidebar. Modern: navy, gold and cream with the Aura Orbit navigation. */
export type ThemeName = 'classic' | 'modern';

export interface ThemeState {
  /** The user's choice; kept until the page is reloaded (browser storage is not allowed in this application). */
  readonly choice: ThemeName;
  readonly setChoice: (theme: ThemeName) => void;
  /** Reports whether the application shell is shown: the public and sign-in pages always keep their own look. */
  readonly setInShell: (inShell: boolean) => void;
}

export const ThemeContext = createContext<ThemeState | null>(null);

export function useTheme(): ThemeState {
  const state = useContext(ThemeContext);
  if (!state) throw new Error('useTheme must be used inside ThemeProvider.');
  return state;
}

/** For the application shell: applies the chosen theme while the shell is mounted. */
export function useShellTheme(): ThemeName {
  const { choice, setInShell } = useTheme();
  useLayoutEffect(() => {
    setInShell(true);
    return () => setInShell(false);
  }, [setInShell]);
  return choice;
}
