import { useId } from 'react';
import { ORBIT } from '@/shared/layout/aura/orbitMenuData';

const RADIUS = ORBIT.textRadius;
const LENGTH = 2 * Math.PI * RADIUS;
/** Average width of a letter at the size of the circle text. */
const LETTER = 7.4;

interface HomeHubProps {
  readonly images: readonly string[];
  readonly shown: string;
  readonly title: string;
  readonly circleText: string;
}

/** Centre of the orbit: one round photo, faded over when it changes, with a slowly turning text around it. */
export function HomeHub({ images, shown, title, circleText }: HomeHubProps) {
  const id = useId();
  const repeats = Math.max(1, Math.round(LENGTH / (circleText.length * LETTER)));
  return (
    <>
      <svg key={circleText} aria-hidden="true" viewBox="-170 -170 340 340" className="orbit-text orbit-spin">
        <path id={id} d={`M0 ${-RADIUS}A${RADIUS} ${RADIUS} 0 1 1 -0.01 ${-RADIUS}`} fill="none" />
        <text><textPath href={`#${id}`} textLength={LENGTH - 4}>{circleText.repeat(repeats)}</textPath></text>
      </svg>
      <div className="orbit-hub">
        {images.map((image) => <img key={image} src={image} alt="" className="orbit-image" data-shown={image === shown} />)}
        <span key={title} aria-hidden="true" className="orbit-hub-title">{title}</span>
      </div>
    </>
  );
}
