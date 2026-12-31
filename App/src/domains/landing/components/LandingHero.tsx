import { HERO, landingColors, u } from '../models/landingContent';
import { ArrowIcon, AwardIcon } from './LandingIcons';
import { LandingShowcase } from './LandingShowcase';

const HEADLINE = {
  fontFamily: "'Playfair Display Variable', Georgia, serif", fontWeight: 700, lineHeight: 1.125, letterSpacing: 'normal', color: landingColors.heading,
  // The second limit keeps the longest line inside a phone screen.
  fontSize: `min(${u(48)}, 10.4vw)`, marginTop: u(20), marginBottom: u(16),
} as const;

const ACTION = { height: u(42), paddingInline: u(21), borderRadius: u(7), fontSize: u(14.8), gap: u(9) } as const;

function Award() {
  const { text, background, border } = landingColors.award;
  return (
    <span className="inline-flex items-center rounded-full border" style={{ height: u(28), paddingInline: u(12), gap: u(7), fontSize: u(13.5), color: text, background, borderColor: border }}>
      <AwardIcon size={15} />{HERO.badge}
    </span>
  );
}

/** The two buttons of the reference; static by requirement, so they are not rendered as controls. */
function Actions() {
  return (
    <div className="flex flex-wrap font-medium" style={{ gap: u(14), marginTop: u(29) }}>
      <span className="inline-flex items-center text-white" style={{ ...ACTION, background: landingColors.button }}>{HERO.primaryAction}<ArrowIcon size={14} /></span>
      <span className="inline-flex items-center border bg-white/70" style={{ ...ACTION, borderColor: landingColors.outline, color: landingColors.title }}>{HERO.secondaryAction}</span>
    </div>
  );
}

/** Badge, headline, text and buttons on the left, the product pictures on the right. */
export function LandingHero() {
  return (
    <section className="flex flex-1 flex-col items-center justify-between gap-10 py-10 lg:flex-row lg:py-0">
      <div className="w-full lg:w-auto">
        <Award />
        <h1 style={HEADLINE}>{HERO.title.map((line) => <span key={line} className="block whitespace-nowrap">{line}</span>)}</h1>
        <p className="m-0" style={{ maxWidth: u(470), fontSize: u(17), lineHeight: 1.47, color: landingColors.text }}>{HERO.text}</p>
        <Actions />
        <p className="m-0" style={{ marginTop: u(27), fontSize: u(13.1), lineHeight: 1.53, color: landingColors.icon }}>{HERO.points}</p>
      </div>
      <LandingShowcase />
    </section>
  );
}
