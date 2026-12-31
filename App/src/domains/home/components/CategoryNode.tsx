import type { CSSProperties } from 'react';
import { nodePosition, orbitNumber } from '@/shared/layout/aura/orbitMenuData';
import { CATEGORIES, type CategoryKey, type JewelleryCategory } from '../models/homeContent';
import { CategoryIcon } from './CategoryIcon';

interface CategoryNodeProps {
  readonly category: JewelleryCategory;
  readonly index: number;
  readonly active: boolean;
  readonly onChoose: (key: CategoryKey) => void;
}

/** Where the label sits: away from the centre. */
function labelSide(x: number, y: number): 'top' | 'bottom' | 'left' | 'right' {
  if (x === 0) return y < 0 ? 'top' : 'bottom';
  return x < 0 ? 'left' : 'right';
}

/** One jewellery category on the orbit. */
export function CategoryNode({ category, index, active, onChoose }: CategoryNodeProps) {
  const { key, title } = category;
  const { x, y } = nodePosition(index, CATEGORIES.length);
  return (
    <li className="orbit-node" style={{ '--x': x, '--y': y, '--i': index } as CSSProperties} data-side={labelSide(x, y)} data-active={active}>
      <button type="button" aria-pressed={active} onClick={() => onChoose(key)}>
        <CategoryIcon category={key} />
        <span className="orbit-label"><span aria-hidden="true" className="orbit-number">{orbitNumber(index)} </span>{title}</span>
      </button>
    </li>
  );
}
