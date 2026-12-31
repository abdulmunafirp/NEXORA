import { useEffect, useState } from 'react';
import { useLocation } from 'react-router';
import { isDialogOpen } from '../openDialog';

/** Alt+M; `code` is used because Alt changes the typed character on a Mac. */
const isHotkey = (event: KeyboardEvent): boolean => event.altKey && !event.ctrlKey && !event.metaKey && event.code === 'KeyM';

/** Open state of the orbit navigation: Alt+M opens and closes it, Escape or another page closes it. */
export function useOrbitMenu(enabled: boolean) {
  const { pathname } = useLocation();
  const [openedAt, setOpenedAt] = useState<string | null>(null);
  const open = enabled && openedAt === pathname;
  useEffect(() => {
    if (!enabled) return undefined;
    const onKeyDown = (event: KeyboardEvent) => {
      if (isDialogOpen()) return;
      if (isHotkey(event)) {
        event.preventDefault();
        setOpenedAt(open ? null : pathname);
      } else if (event.key === 'Escape') {
        setOpenedAt(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [enabled, open, pathname]);
  return { open, toggle: () => setOpenedAt(open ? null : pathname), close: () => setOpenedAt(null) };
}
