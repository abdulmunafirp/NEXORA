import { appConfig } from '@/config/env';
import { brandColors } from '@/shared/theme/theme';

const GOLD_TEXT = {
  backgroundImage: `linear-gradient(160deg, #d9b86a 0%, ${brandColors.accent} 55%, #8f6b22 100%)`,
  WebkitBackgroundClip: 'text',
  backgroundClip: 'text',
  color: 'transparent',
} as const;

const TAGLINE: readonly string[] = ['Smarter', 'Simpler', 'Stronger'];

const DESCRIPTION =
  'Powering businesses with innovative technology, intelligent automation, and smart digital solutions that simplify operations and drive meaningful growth. ' +
  'Nexora brings people, processes, and business information together through a unified, flexible, and scalable platform designed to meet the evolving needs of modern organisations. ' +
  'We empower businesses to enhance productivity, make smarter decisions, and unlock new opportunities through seamless digital experiences. ' +
  'Our vision is to transform the way businesses work today while building a smarter, more connected, and successful tomorrow.';

/** Gold initial of the application name (the brand mark of the sign-in pages). */
export function BrandMonogram({ className }: { readonly className: string }) {
  return <span aria-hidden="true" className={`font-bold leading-none ${className}`} style={GOLD_TEXT}>{appConfig.appName.charAt(0)}</span>;
}

/** Navy rail on the left edge (tablet and desktop): monogram and a short gold rule. */
export function AuthSideRail() {
  return (
    <div className="hidden w-[60px] shrink-0 flex-col items-center gap-10 pt-8 md:flex" style={{ background: brandColors.primaryDeep }}>
      <BrandMonogram className="text-3xl" />
      <span className="h-24 w-px" style={{ background: brandColors.accent }} />
    </div>
  );
}

function Tagline() {
  return (
    <p className="m-0 flex items-center gap-4 text-sm font-medium uppercase tracking-[0.3em] text-ink">
      {TAGLINE.map((word, i) => (
        <span key={word} className="flex items-center gap-4">
          {i > 0 && <span aria-hidden="true">•</span>}
          {word}
        </span>
      ))}
    </p>
  );
}

/** Left side of the sign-in page (desktop): monogram with the application name, tagline and a short description. */
export function AuthBrandPanel() {
  return (
    <aside className="hidden max-w-[460px] flex-col gap-3 self-start pt-[8vh] lg:flex">
      <div className="flex items-center gap-5">
        <BrandMonogram className="text-[72px]" />
        <span className="text-[30px] font-semibold leading-none" style={{ color: brandColors.primaryDeep }}>{appConfig.appName}</span>
      </div>
      <Tagline />
      <p className="m-0 text-base leading-relaxed text-ink-muted">{DESCRIPTION}</p>
    </aside>
  );
}
