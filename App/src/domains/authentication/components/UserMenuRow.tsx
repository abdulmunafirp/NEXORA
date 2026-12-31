import type { ReactNode } from 'react';

export interface UserMenuRowProps {
  readonly icon: ReactNode;
  readonly title: string;
  readonly hint: string;
  readonly accent: { readonly color: string; readonly tint: string };
}

/** Menu entry: icon on a tinted tile, title and what it is for. */
export function UserMenuRow({ icon, title, hint, accent }: UserMenuRowProps) {
  return (
    <span className="flex items-center gap-3">
      <span aria-hidden="true" className="flex size-9 shrink-0 items-center justify-center rounded-md text-base" style={{ color: accent.color, background: accent.tint }}>{icon}</span>
      <span className="flex min-w-0 flex-col leading-tight">
        <span className="truncate font-medium">{title}</span>
        <span className="truncate text-xs text-ink-muted">{hint}</span>
      </span>
    </span>
  );
}
