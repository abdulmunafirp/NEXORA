import type { CSSProperties } from 'react';
import { HERO, landingColors, SHOWCASE, u, type ShowcaseItem } from '../models/landingContent';
import { StarIcon } from './LandingIcons';

/** Position and size inside the collage, in reference pixels. */
const box = (left: number, top: number, width: number, height: number): CSSProperties => ({ left: u(left), top: u(top), width: u(width), height: u(height) });

const FRAME = { padding: u(6), borderRadius: u(14), boxShadow: '0 8px 24px rgb(60 45 30 / 0.18), inset 0 0 0 1px rgb(255 255 255 / 0.75)' } as const;

/** Product picture in a translucent frame with its caption. */
function Picture({ item, position }: { readonly item: ShowcaseItem; readonly position: CSSProperties }) {
  return (
    <figure className="absolute m-0 bg-white/50 backdrop-blur-sm" style={{ ...position, ...FRAME }}>
      <img src={item.image} alt="" className="block size-full object-cover" style={{ borderRadius: u(9) }} />
      <figcaption className="absolute whitespace-nowrap bg-white shadow-md" style={{ left: u(16), bottom: u(16), padding: `${u(3)} ${u(8)}`, borderRadius: u(4), fontSize: u(11.3), lineHeight: 1.6, color: landingColors.title }}>{item.caption}</figcaption>
    </figure>
  );
}

const PILL = 'absolute inline-flex items-center justify-center whitespace-nowrap rounded-full border shadow-sm';

/** The overlapping pictures with "New Arrival" and the rating, as placed in the reference. */
export function LandingShowcase() {
  const { award, rating } = landingColors;
  return (
    <div className="landing-showcase relative shrink-0" style={{ width: u(461), height: u(433), marginRight: u(44) }}>
      <Picture item={SHOWCASE.ring} position={box(0, 77, 272, 271)} />
      <Picture item={SHOWCASE.pendant} position={box(244, 0, 217, 217)} />
      <Picture item={SHOWCASE.earrings} position={box(244, 239, 177, 194)} />
      <span className={PILL} style={{ ...box(131, 28, 92, 27), fontSize: u(13.2), color: award.text, background: award.background, borderColor: award.border }}>{HERO.newArrival}</span>
      <span className={PILL} style={{ ...box(77, 369, 146, 28), gap: u(5), fontSize: u(13.2), color: rating.text, background: rating.background, borderColor: rating.border }}>
        <span className="flex" style={{ color: rating.star }}><StarIcon size={14} /></span>{HERO.rating}
      </span>
    </div>
  );
}
