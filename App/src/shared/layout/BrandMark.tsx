interface BrandMarkProps {
  readonly name: string;
  readonly collapsed: boolean;
}

/**
 * Text wordmark used until the client logo is supplied in docs/reference (decision D9).
 */
export function BrandMark({ name, collapsed }: BrandMarkProps) {
  return (
    <div className="flex h-16 items-center gap-3 px-5" aria-label={name}>
      <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-md bg-white text-sm font-bold text-brand-dark">
        {name.charAt(0)}
      </span>
      {!collapsed && <span className="text-base font-semibold tracking-[0.18em] text-white">{name}</span>}
    </div>
  );
}
