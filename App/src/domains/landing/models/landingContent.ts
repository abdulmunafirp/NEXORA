/** Static content of the public landing page, taken from docs/UI/reference/application_landing_page.jpeg. */
const image = (file: string) => `${import.meta.env.BASE_URL}branding/${file}`;

/** Images are served from public/branding (replaceable without a rebuild). */
export const LANDING_BACKGROUND = image('landing-background.jpg');

/** Colours of the reference that belong to this page only; the button is the client's navy. */
export const landingColors = {
  heading: '#1a1744',
  title: '#0b0f24',
  text: '#2f3440',
  muted: '#565e69',
  icon: '#4b5058',
  button: '#000916',
  outline: '#cfc9c4',
  headerLine: '#dcd7d1',
  award: { text: '#2a2760', background: '#ecebfc', border: '#cfcbee' },
  rating: { text: '#796635', background: '#fff5d1', border: '#f0d78c', star: '#f0a030' },
  header: 'linear-gradient(90deg, #f8f7f5 0%, #f0ede8 30%, #f0e7df 66%, #e1d8d1 100%)',
} as const;

export const NAV_LABELS = ['Collections', 'Rings', 'Necklaces', 'Earrings', 'About'] as const;

export const HERO = {
  badge: '#1 Crafted Fine Jewelry',
  title: ['Timeless Elegance,', 'Crafted for You.'],
  text: 'Discover our curated collection of fine gold, diamond, and artisan jewelry.',
  primaryAction: 'Explore Collection',
  secondaryAction: 'Learn More',
  points: 'Handcrafted responsibly • Conflict-free diamonds • Lifetime warranty',
  newArrival: 'New Arrival',
  rating: '4.9 (240 reviews)',
} as const;

export interface ShowcaseItem {
  readonly image: string;
  readonly caption: string;
}

export const SHOWCASE: { readonly ring: ShowcaseItem; readonly pendant: ShowcaseItem; readonly earrings: ShowcaseItem } = {
  ring: { image: image('landing-ring.jpg'), caption: 'The Aurora Diamond Ring • 18k Gold' },
  pendant: { image: image('landing-pendant.jpg'), caption: 'Serenade Pendant • $1,250' },
  earrings: { image: image('landing-earrings.jpg'), caption: 'Daphne Pearl Drops' },
};

export interface LandingCategory {
  readonly title: string;
  readonly link: string;
  readonly styles: string;
  readonly image: string;
  readonly background: string;
  readonly border: string;
  readonly pill: { readonly text: string; readonly background: string; readonly border: string };
}

export const CATEGORIES: readonly LandingCategory[] = [
  { title: 'Rings', link: 'Shop Rings', styles: '120+ Styles', image: image('landing-category-rings.jpg'), background: '#eef4ff', border: '#c3d4f0', pill: { text: '#2b4478', background: '#deeafd', border: '#c3d4f0' } },
  { title: 'Necklaces', link: 'Shop Necklaces', styles: '85 Styles', image: image('landing-category-necklaces.jpg'), background: '#eafbf0', border: '#b9e3c8', pill: { text: '#205c3a', background: '#d5f5e0', border: '#b9e3c8' } },
  { title: 'Earrings', link: 'Shop Earrings', styles: '94 Styles', image: image('landing-category-earrings.jpg'), background: '#fff2ec', border: '#f3cdbd', pill: { text: '#84392a', background: '#ffe5da', border: '#f3cdbd' } },
  { title: 'Bracelets', link: 'Shop Bracelets', styles: '60 Styles', image: image('landing-category-bracelets.jpg'), background: '#f5f2fc', border: '#d3c8ee', pill: { text: '#46338a', background: '#e8e1fa', border: '#d3c8ee' } },
];

export { u } from '@/shared/layout/referenceScale';
