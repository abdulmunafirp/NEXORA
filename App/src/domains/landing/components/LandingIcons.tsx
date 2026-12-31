import type { ReactNode } from 'react';
import { u } from '../models/landingContent';

interface IconProps {
  readonly size: number;
}

/** Line icons drawn after the landing reference (its stroke style is not part of the Ant Design set). */
function LineIcon({ size, children }: IconProps & { readonly children: ReactNode }) {
  return (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"
      className="shrink-0" style={{ width: u(size), height: u(size) }}>
      {children}
    </svg>
  );
}

export const SearchIcon = ({ size }: IconProps) => <LineIcon size={size}><circle cx="11" cy="11" r="8.5" /><path d="m17.2 17.2 5 5" /></LineIcon>;

export const BagIcon = ({ size }: IconProps) => <LineIcon size={size}><rect x="2.5" y="7" width="19" height="15.5" rx="3" /><path d="M7.5 10.5V6a4.5 4.5 0 0 1 9 0v4.5" /></LineIcon>;

export const AwardIcon = ({ size }: IconProps) => <LineIcon size={size}><circle cx="12" cy="8.5" r="7" /><path d="M7.5 14.5V23l4.5-3 4.5 3v-8.5" /></LineIcon>;

export const ArrowIcon = ({ size }: IconProps) => <LineIcon size={size}><path d="M3 12h18M14 5l7 7-7 7" /></LineIcon>;

export const StarIcon = ({ size }: IconProps) => (
  <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true" className="shrink-0" style={{ width: u(size), height: u(size) }}>
    <path d="m12 1.5 3.2 6.9 7.5.9-5.5 5.2 1.4 7.4L12 18.2l-6.6 3.7 1.4-7.4-5.5-5.2 7.500-.9z" />
  </svg>
);
