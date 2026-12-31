import { appConfig } from '@/config/env';
import { BrandLogo } from '@/shared/layout/BrandMark';
import { u } from '@/shared/layout/referenceScale';

/** Photo of the client's brand guide (docs/UI/reference/YOA.pdf, page 6), served from public/branding: replaceable without a rebuild. */
const PHOTO = `${import.meta.env.BASE_URL}branding/login-photo.webp`;

/** Brand lines, colours and typefaces of the same guide. */
const BRAND_LINE = 'Emotions Beyond Status';
const BRAND_PROMISE = 'Your Own Aura';
const BRAND = {
  navy: '#000916', gold: '#d2a552', cream: '#fff6e9',
  display: "'Julius Sans One', var(--font-sans)", text: "'Quicksand Variable', var(--font-sans)",
} as const;

/** The photo runs into navy at the bottom, so the brand line stays readable. */
const PANEL_BACKGROUND = [
  'linear-gradient(180deg, rgb(0 9 22 / 0%) 44%, rgb(0 9 22 / 6%) 53%, rgb(0 9 22 / 30%) 64%, rgb(0 9 22 / 72%) 76%, rgb(0 9 22 / 92%) 88%, #000916 100%)',
  `url("${PHOTO}") center / cover no-repeat`,
  BRAND.navy,
].join(', ');

/** Wait after the page opens before the brand line appears, in ms (styles: .brand-* in styles/index.css). */
const BRAND_DELAY = 1000;

/** Start of the first letter, after the gold rule, and the time between two letters, in ms. */
const LETTERS = { start: BRAND_DELAY + 450, step: 45 } as const;

/** The brand line, letter by letter; screen readers get it as one text. Words never break inside. */
function AnimatedBrandLine() {
  const words = BRAND_LINE.split(' ');
  const firstLetter = (word: number) => words.slice(0, word).join(' ').length;
  return (
    <>
      <span className="sr-only">{BRAND_LINE}</span>
      <span aria-hidden="true">
        {words.map((word, index) => (
          <span key={word} className="inline-block whitespace-nowrap" style={{ marginRight: '0.28em' }}>
            {[...word].map((letter, position) => (
              <span key={`${letter}${position}`} className="brand-letter" style={{ animationDelay: `${LETTERS.start + (firstLetter(index) + position) * LETTERS.step}ms` }}>{letter}</span>
            ))}
          </span>
        ))}
      </span>
    </>
  );
}

/** Logo, client name and tagline (top left of the panel). */
function PanelBrand() {
  return (
    <div className="flex items-center" style={{ gap: u(12) }}>
      <BrandLogo variant="gold" size={u(36)} />
      <div className="flex flex-col" style={{ color: BRAND.navy }}>
        <span style={{ fontFamily: BRAND.display, fontSize: u(19), lineHeight: u(21) }}>{appConfig.appName}</span>
        <span className="font-semibold" style={{ fontSize: u(10.5), lineHeight: u(15), letterSpacing: '0.16em' }}>{appConfig.appTagline}</span>
      </div>
    </div>
  );
}

/** Left half of the sign-in pages on desktops: one brand photo with the client's brand line. */
export function AuthBrandPanel() {
  return (
    <aside className="hidden w-1/2 shrink-0 flex-col justify-between lg:flex" style={{ background: PANEL_BACKGROUND, padding: u(40), fontFamily: BRAND.text, letterSpacing: 0 }}>
      <PanelBrand />
      <div className="flex flex-col">
        <span aria-hidden="true" className="brand-rule" style={{ width: u(44), height: u(2), background: BRAND.gold, animationDelay: `${BRAND_DELAY}ms` }} />
        <p style={{ margin: `${u(20)} 0 0`, fontFamily: BRAND.display, fontSize: u(36), lineHeight: u(44), color: BRAND.cream }}><AnimatedBrandLine /></p>
        <p className="brand-promise font-medium" style={{ margin: `${u(8)} 0 0`, fontSize: u(15), lineHeight: u(22), letterSpacing: '0.06em', color: BRAND.gold, animationDelay: `${LETTERS.start + BRAND_LINE.length * LETTERS.step + 200}ms` }}>{BRAND_PROMISE}</p>
      </div>
    </aside>
  );
}
