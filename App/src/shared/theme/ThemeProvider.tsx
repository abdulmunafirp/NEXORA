import { ConfigProvider } from 'antd';
import { useLayoutEffect, useMemo, useState, type ReactNode } from 'react';
import { modernTheme } from './modernTheme';
import { appTheme, componentDefaults } from './theme';
import { ThemeContext, type ThemeName } from './themeContext';

/** Applies the chosen theme to Ant Design (tokens) and to the page (`data-theme` for styles/modern.css). */
export function ThemeProvider({ children }: { readonly children: ReactNode }) {
  const [choice, setChoice] = useState<ThemeName>('classic');
  const [inShell, setInShell] = useState(false);
  const modern = inShell && choice === 'modern';
  useLayoutEffect(() => {
    if (!modern) return undefined;
    document.documentElement.dataset['theme'] = 'modern';
    return () => { delete document.documentElement.dataset['theme']; };
  }, [modern]);
  const state = useMemo(() => ({ choice, setChoice, setInShell }), [choice]);
  return (
    <ThemeContext value={state}>
      <ConfigProvider theme={modern ? modernTheme : appTheme} {...componentDefaults}>{children}</ConfigProvider>
    </ThemeContext>
  );
}
