import { ORBIT, nodePosition } from './orbitMenuData';

const { width, height, radius, middle, hub, outer } = ORBIT;

/** The thin rings, scale marks and connecting dots behind the nodes. Decoration only. */
export function OrbitRings({ count, activeIndex }: { readonly count: number; readonly activeIndex: number }) {
  const { x, y } = nodePosition(Math.max(activeIndex, 0), count);
  const inner = middle / radius;
  return (
    <svg aria-hidden="true" viewBox={`${-width / 2} ${-height / 2} ${width} ${height}`} className="orbit-rings">
      <circle r={outer} strokeOpacity="0.55" strokeWidth="1.4" />
      <circle r={outer + 95} strokeOpacity="0.18" />
      <path d={`M${-outer} 0H${outer}M0 ${-outer}V${outer}`} strokeOpacity="0.14" />
      <g className="orbit-spin">
        <circle r={radius + 14} strokeOpacity="0.4" strokeDasharray="1.5 4" />
        <circle r={radius - 12} strokeOpacity="0.4" strokeDasharray="7 6" />
      </g>
      <circle r={radius} strokeOpacity="0.75" strokeWidth="1.6" />
      <circle r={middle} strokeOpacity="0.7" strokeWidth="1.4" />
      <circle r={middle - 8} strokeOpacity="0.45" strokeWidth="6" strokeDasharray="1 8.65" />
      <circle r={hub} strokeWidth="1.8" className="orbit-hub-ring" />
      <path d={`M${x * inner} ${y * inner}L${x} ${y}`} strokeOpacity="0.8" />
      <circle cx={x * inner} cy={y * inner} r="5.5" className="orbit-dot" />
    </svg>
  );
}
