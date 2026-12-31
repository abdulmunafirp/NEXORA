import type { CSSProperties } from 'react';
import type { NavModule } from '../navigation/navigationModel';
import { nodePosition, orbitNumber, orbitTitle } from './orbitMenuData';
import { OrbitIcon } from './OrbitIcon';

export interface NodeHandlers {
  readonly onHover: (key: string) => void;
  readonly onLeave: () => void;
  readonly onFocus: (key: string) => void;
  readonly onChoose: (module: NavModule) => void;
}

interface OrbitNodeProps extends NodeHandlers {
  readonly module: NavModule;
  readonly index: number;
  readonly count: number;
  readonly active: boolean;
  /** The module of the page behind the overlay. */
  readonly current: boolean;
}

/** Where the label sits: away from the centre. */
function labelSide({ x, y }: { readonly x: number; readonly y: number }): 'top' | 'bottom' | 'left' | 'right' {
  if (Math.abs(x) < 20) return y < 0 ? 'top' : 'bottom';
  return x < 0 ? 'left' : 'right';
}

/** One module on the orbit: gold circle with its icon, number and name. */
export function OrbitNode({ module, index, count, active, current, onHover, onLeave, onFocus, onChoose }: OrbitNodeProps) {
  const position = nodePosition(index, count);
  const style = { '--x': position.x, '--y': position.y, '--i': index } as CSSProperties;
  return (
    <li className="orbit-node" style={style} data-side={labelSide(position)} data-active={active}>
      <button type="button" aria-current={current ? 'true' : undefined} data-initial-focus={active || undefined}
        onPointerEnter={() => onHover(module.key)} onPointerLeave={onLeave} onFocus={() => onFocus(module.key)} onClick={() => onChoose(module)}>
        <OrbitIcon module={module} />
        <span className="orbit-label"><span aria-hidden="true" className="orbit-number">{orbitNumber(index)} </span>{orbitTitle(module)}</span>
      </button>
    </li>
  );
}
