import type { CategoryKey } from '../models/homeContent';

/** Line drawings of the ornaments, in the style of the menu's gold circles (32 x 32). */
const DRAWINGS: Readonly<Record<CategoryKey, string>> = {
  chains: 'M8 4.5a4 3 0 1 0 .01 0M12 9.5a4 3 0 1 0 .01 0M16 14.5a4 3 0 1 0 .01 0M20 19.5a4 3 0 1 0 .01 0M23.5 23.5a3.5 2.5 0 1 0 .01 0',
  bangles: 'M16 4.5a11.5 5.5 0 1 0 .01 0M4.5 10v5c0 3 5.1 5.5 11.5 5.5S27.5 18 27.5 15v-5M4.5 17v4.5c0 3 5.1 5.5 11.5 5.5s11.5-2.5 11.5-5.5V17',
  rings: 'M16 12.5a8.5 8.5 0 1 0 .01 0M11.5 3.5h9l3 3.7L16 13 8.5 7.2zM8.5 7.2h15M13.2 7.2 16 13l2.8-5.8',
  earrings: 'M9 4a2 2 0 1 0 .01 0M9 8v4M9 12c-3 0-4.5 3-5 7h10c-.5-4-2-7-5-7zM6 22v2M9 22v3.5M12 22v2M23 4a2 2 0 1 0 .01 0M23 8v4M23 12c-3 0-4.5 3-5 7h10c-.5-4-2-7-5-7zM20 22v2M23 22v3.5M26 22v2',
  necklaces: 'M4 4c0 11 4.5 17.5 12 17.5S28 15 28 4M7 13.5l-2.5 2M10.2 18l-1.7 2.8M21.8 18l1.7 2.8M25 13.5l2.5 2M16 21.5l-2.7 3.7L16 29l2.7-3.8z',
  pendants: 'M5 3l11 12L27 3M16 15a1.5 1.5 0 1 0 .01 0M16 18c3.5 3.3 4.8 5 4.8 7a4.8 4.5 0 0 1-9.6 0c0-2 1.3-3.7 4.8-7z',
};

/** Gold circle with the drawing of a category. */
export function CategoryIcon({ category }: { readonly category: CategoryKey }) {
  return (
    <span aria-hidden="true" className="orbit-icon home-icon">
      <svg viewBox="0 0 32 32" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round"><path d={DRAWINGS[category]} /></svg>
    </span>
  );
}
