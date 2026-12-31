/** Client logos (docs/UI/logo-owl.png and logo-gold.png, trimmed to 320 px high), served from public/branding: replaceable without a rebuild. */
const LOGOS = {
  owl: `${import.meta.env.BASE_URL}branding/yoa-owl.webp`,
  gold: `${import.meta.env.BASE_URL}branding/yoa-gold.webp`,
} as const;

interface BrandLogoProps {
  /** Height in pixels, or a CSS length; the width follows. */
  readonly size: number | string;
  /** The gold mark is used on the sign-in pages, the owl everywhere else. */
  readonly variant?: keyof typeof LOGOS;
  /** Text for assistive technology; leave out where the name stands next to the logo. */
  readonly alt?: string;
}

/** Client logo. Made for light backgrounds. */
export function BrandLogo({ size, variant = 'owl', alt = '' }: BrandLogoProps) {
  return <img src={LOGOS[variant]} alt={alt} className="block w-auto max-w-none shrink-0" style={{ height: size }} />;
}
