import type { NavGroup, NavModule } from '../navigation/navigationModel';

/*
 * Aura Orbit Navigation – what can be adjusted here:
 * - ORBIT: size of the orbit in design pixels. The whole drawing scales with the window (--o in styles/modern.css);
 *   change `radius` to move the nodes and their ring, `hub` and `textRadius` for the centre.
 * - ORBIT_START: angle of the first node (0 = top, clockwise). The nodes share the circle evenly, whatever their number.
 * - MODULE_ART: centre photo and short text per module, by menu code. The photos are in public/branding (square, about
 *   520 x 520 px, shown as a circle): replace a file or point to a new one.
 * - MOTIFS: line drawings of the nodes, one <symbol> per menu code in public/branding/yoa-motifs.svg.
 * Photos, drawings and pattern come from the client's brand guide, docs/UI/reference/YOA.pdf.
 */
export const ORBIT = { width: 860, height: 680, radius: 250, middle: 185, textRadius: 148, hub: 121, outer: 415 } as const;

export const ORBIT_MENU_ID = 'aura-orbit-menu';

const ORBIT_START = 0;

/** Middle of a node, relative to the middle of the orbit. */
export function nodePosition(index: number, count: number): { readonly x: number; readonly y: number } {
  const angle = ORBIT_START + (index / Math.max(count, 1)) * 2 * Math.PI;
  return { x: Math.round(Math.sin(angle) * ORBIT.radius), y: Math.round(-Math.cos(angle) * ORBIT.radius) };
}

interface ModuleArt {
  readonly image: string;
  readonly caption: string;
}

const AURA = '/branding/yoa-photo-aura.webp';
const NECKLACE = '/branding/yoa-photo-necklace.webp';
const SKETCH = '/branding/yoa-photo-sketch.webp';
const ATELIER = '/branding/yoa-photo-atelier.webp';

export const ORBIT_IMAGES: readonly string[] = [AURA, NECKLACE, SKETCH, ATELIER];

const MOTIFS = '/branding/yoa-motifs.svg';

const MODULE_ART: Readonly<Record<string, ModuleArt>> = {
  overview: { image: AURA, caption: 'Your business at a glance' },
  masters: { image: NECKLACE, caption: 'Customers and suppliers' },
  inventory: { image: ATELIER, caption: 'Rates, stock and movements' },
  purchasing: { image: SKETCH, caption: 'Bills, payments and karigar work' },
  sales: { image: NECKLACE, caption: 'Orders, invoices and old gold' },
  accounts: { image: AURA, caption: 'Ledgers, vouchers and banking' },
  reports: { image: SKETCH, caption: 'Statements, registers and stock' },
  administration: { image: ATELIER, caption: 'Users, settings and audit' },
};

export const artOf = (module: NavModule): ModuleArt => MODULE_ART[module.key] ?? { image: AURA, caption: module.title };

/** Address of a module's drawing; undefined for modules without one (they show their menu icon). */
export const motifOf = (module: NavModule): string | undefined => (module.key in MODULE_ART ? `${MOTIFS}#${module.key}` : undefined);

/** A module with a single menu is shown under the menu's name and opens it directly. */
export const singleGroup = (module: NavModule): NavGroup | undefined => (module.groups.length === 1 ? module.groups[0] : undefined);

export const orbitTitle = (module: NavModule): string => singleGroup(module)?.title ?? module.title;

export const orbitNumber = (index: number): string => `${String(index + 1).padStart(2, '0')} //`;

export const TAGLINE = 'Emotions Beyond Status • Your Own Aura';
