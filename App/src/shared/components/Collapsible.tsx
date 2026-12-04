import type { ReactNode } from 'react';

interface CollapsibleProps {
  readonly open: boolean;
  /** Referenced by the toggle's `aria-controls`. */
  readonly id?: string;
  readonly children: ReactNode;
}

/**
 * Animated show/hide of content with its natural height (`collapsible` in index.css: a grid row easing between 0fr and
 * 1fr, instant when the user prefers reduced motion). The content stays mounted, so form values and state are kept;
 * while closed it is `inert`, so keyboard focus and screen readers skip it.
 */
export function Collapsible({ open, id, children }: CollapsibleProps) {
  return (
    <div id={id} className="collapsible" data-open={open} inert={!open}>
      <div className="collapsible-inner">{children}</div>
    </div>
  );
}
