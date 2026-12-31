import { useState } from 'react';
import type { NavModule } from '../navigation/navigationModel';

/** Sections with a heading that are open at first; the ones below start closed. */
const OPEN_AT_FIRST = 3;

type Choices = Readonly<Record<string, boolean>>;

const opened = (key: string | undefined): Choices => (key ? { [key]: true } : {});

/**
 * Which sections of the sidebar are open: the first ones until the user closes them, the others once the user opens them.
 * Opening a page opens its section, so the selected entry is always in sight.
 */
export function useOpenSections(modules: readonly NavModule[], currentModule: string | undefined) {
  const [state, setState] = useState<{ readonly module: string | undefined; readonly choices: Choices }>({ module: currentModule, choices: opened(currentModule) });
  if (state.module !== currentModule) { // adjust state during render
    setState({ module: currentModule, choices: { ...state.choices, ...opened(currentModule) } });
  }
  const openAtFirst = modules.filter((module) => module.groups.length > 1).slice(0, OPEN_AT_FIRST).map((module) => module.key);
  const isOpen = (key: string): boolean => state.choices[key] ?? openAtFirst.includes(key);
  const toggle = (key: string) => setState({ ...state, choices: { ...state.choices, [key]: !isOpen(key) } });
  return { isOpen, toggle };
}
