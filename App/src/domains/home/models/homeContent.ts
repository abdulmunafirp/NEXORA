/**
 * Content of the public homepage. The photos are YOA's own, from yoajewel.com, in public/branding/home: `<category>.webp`
 * fills the page (1920 x 1080, the piece right of the middle), `hub-<category>.webp` the round frame (520 x 520). Replace
 * a file to change a picture. The texts about YOA come from the client's brand guide (docs/UI/reference/YOA.pdf).
 */
const photo = (file: string) => `${import.meta.env.BASE_URL}branding/${file}`;

export type CategoryKey = 'chains' | 'bangles' | 'rings' | 'earrings' | 'necklaces' | 'pendants';

export interface JewelleryCategory {
  readonly key: CategoryKey;
  readonly title: string;
  /** Fills the page while the category is chosen. */
  readonly background: string;
  /** Round photo in the centre of the orbit. */
  readonly image: string;
}

const category = (key: CategoryKey, title: string): JewelleryCategory => ({
  key, title, background: photo(`home/${key}.webp`), image: photo(`home/hub-${key}.webp`),
});

export const CATEGORIES: readonly JewelleryCategory[] = [
  category('chains', 'Chains'),
  category('bangles', 'Bangles'),
  category('rings', 'Rings'),
  category('earrings', 'Earrings'),
  category('necklaces', 'Necklaces'),
  category('pendants', 'Pendants'),
];

/** Shown first: the ring of the first banner on yoajewel.com. */
export const FIRST_CATEGORY: CategoryKey = 'rings';

/** How long a category stays before the next one follows by itself. */
export const ROTATION_MS = 5000;

/** How long the pages take to slide when the visitor scrolls. */
export const SLIDE_MS = 900;

export type HomeView = 'collections' | 'contacts' | 'about';

/** The pages in the order in which they follow when scrolling. */
export const HOME_LINKS: readonly { readonly view: HomeView; readonly label: string; readonly hash: string }[] = [
  { view: 'collections', label: 'Collections', hash: '' },
  { view: 'contacts', label: 'Contacts', hash: '#contacts' },
  { view: 'about', label: 'About', hash: '#about' },
];

/** Texts from yoajewel.com/about-us; the picture is that of page 7 of the brand guide. */
export const ABOUT = {
  title: 'About us',
  image: photo('home/about.webp'),
  lead: 'YOA is a jewellery designing home where your emotions meet jewellery.',
  company: [
    'Every design begins with your vision and is brought to life by a team of professional jewellery designers who manage, create, and refine each step of the process with precision, creativity, and care. At YOA, we don’t just create ornaments — we translate your thoughts, emotions, and style into meaningful, one-of-a-kind designs, crafted exactly the way you imagine. Whether you prefer your design in gold, silver, or as a high-quality CAD file, we ensure it reflects your story.',
    'YOA offers complete flexibility — for customers who wear, for manufacturers who craft, and for brands who seek exclusive custom design solutions. We believe jewellery is more than appearance — it holds memories, messages, and emotions. That’s why every design at YOA is personalised, purposeful, and timeless. From hand-sketched ideas to polished digital files or ready-to-make formats, we handle every phase with dedication to detail and emotion. At YOA, design is not just part of the product — it is the soul of the product. And that’s what makes us more than a studio — we are your jewel designing home.',
  ],
  goals: [
    { title: 'Our mission', text: 'At YOA, our mission is to bring personal stories, emotions, and dreams to life through custom jewellery design. We exist to empower individuals, creators, and brands by offering original, design-led jewellery solutions — crafted not just with precision, but with heart. Whether in gold, silver, or digital form, we believe every design should reflect the soul of its wearer. Our mission is to redefine jewellery not as a product, but as a deeply personal expression — designed just the way you imagine.' },
    { title: 'Our vision', text: 'To be a globally trusted name in custom jewellery design — where design comes first, emotions are honoured, and jewellery becomes a medium of personal expression. We envision a world where jewellery is not defined by trends or status, but by individual meaning, originality, and emotional connection — all beginning at the home of design: YOA.' },
  ],
  founder: {
    title: 'The founder',
    paragraphs: [
      'To me, YOA is not just a brand or a studio — it’s a space where emotions find their form. As a designer, more than a founder, I see YOA as a place that gives customers the freedom to express their feelings, memories, and dreams. And we, as designers, listen deeply — because those emotions are what we transform into jewellery. I believe YOA holds the customer’s hand from the very beginning of the journey to the final moment when their design comes to life.',
      'We are a team of professional designers who have come to understand one truth: jewellery is not about status — it’s about emotion. Sometimes, it’s something passed down to you. Sometimes, it’s something you’ve always dreamed of wearing. That is your jewellery. That is your luxury. This is the heart of YOA — a jewel designing home built on emotions, expression, and trust.',
    ],
  },
} as const;

export const CONTACTS = {
  title: 'Contact us',
  /** From page 5 of the brand guide, like the look of the page. */
  image: photo('home/contact.webp'),
  intro: 'Tell us your idea, and we will design the piece around it.',
  promise: 'At YOA, every jewellery piece becomes a mirror of your golden self, crafted with your ideas, stories, and feelings, turning them into timeless art.',
  formTitle: 'Get in touch',
  sendNote: 'Opens in your email program, ready to send.',
  pending: 'Our contact details will be published here soon.',
} as const;
