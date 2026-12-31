import { useEffect, useState } from 'react';
import { isDialogOpen } from '../openDialog';

const isShortcut = (event: KeyboardEvent): boolean =>
  (event.ctrlKey || event.metaKey) && !event.shiftKey && !event.altKey && event.key.toLowerCase() === 'k';

/** Ctrl+K (Cmd+K on a Mac) opens the page search and closes it again. */
export function useSearchShortcut() {
  const [open, setOpen] = useState(false);
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!isShortcut(event)) return;
      event.preventDefault(); // browsers use the same keys for their address bar
      if (open) setOpen(false);
      else if (!isDialogOpen()) setOpen(true);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open]);
  return { open, show: () => setOpen(true), close: () => setOpen(false) };
}
