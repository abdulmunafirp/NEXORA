import { useEffect, useRef, useState } from 'react';

/** Pause before a hovered node becomes active, so the way to the quick links may cross other nodes. */
const HOVER_DELAY_MS = 140;

/** The highlighted module: the current one at first, then the hovered (after a short pause), focused or chosen one. */
export function useActiveModule(initial: string | undefined) {
  const [active, setActive] = useState(initial);
  const timer = useRef<number | undefined>(undefined);
  const cancel = () => window.clearTimeout(timer.current);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const activate = (key: string) => { cancel(); setActive(key); };
  const hover = (key: string) => { cancel(); timer.current = window.setTimeout(() => setActive(key), HOVER_DELAY_MS); };
  return { active, activate, hover, cancel };
}
