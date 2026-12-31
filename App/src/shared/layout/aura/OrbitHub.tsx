import { useId } from 'react';
import type { NavModule } from '../navigation/navigationModel';
import { artOf, ORBIT, ORBIT_IMAGES, orbitTitle } from './orbitMenuData';

/** Text along the circle around the centre; repeated so that it always goes the whole way round. */
function CircleText({ text }: { readonly text: string }) {
  const id = useId();
  const r = ORBIT.textRadius;
  const length = 2 * Math.PI * r;
  const repeats = Math.max(1, Math.round(length / (text.length * 7.4)));
  return (
    <svg aria-hidden="true" viewBox="-170 -170 340 340" className="orbit-text orbit-spin">
      <path id={id} d={`M0 ${-r}A${r} ${r} 0 1 1 -0.01 ${-r}`} fill="none" />
      <text><textPath href={`#${id}`} textLength={length - 4}>{text.repeat(repeats)}</textPath></text>
    </svg>
  );
}

/** Centre of the orbit: the jewellery image and name of the highlighted module, faded over when it changes. */
export function OrbitHub({ module }: { readonly module: NavModule }) {
  const { image, caption } = artOf(module);
  const title = orbitTitle(module);
  return (
    <>
      <CircleText key={module.key} text={`${title} • ${caption} • View menus → • `} />
      <div className="orbit-hub">
        {ORBIT_IMAGES.map((source) => <img key={source} src={source} alt="" className="orbit-image" data-shown={source === image} />)}
        <span key={module.key} aria-hidden="true" className="orbit-hub-title">{title}</span>
      </div>
    </>
  );
}
