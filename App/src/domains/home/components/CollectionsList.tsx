import { orbitNumber, TAGLINE } from '@/shared/layout/aura/orbitMenuData';
import { CATEGORIES } from '../models/homeContent';
import { CategoryIcon } from './CategoryIcon';
import type { CollectionsProps } from './CollectionsStage';

/** Phones and tablets: the categories on a golden line; the photo of the chosen one is above them and behind the page. */
export function CollectionsList({ active, onChoose }: CollectionsProps) {
  return (
    <div className="orbit-list">
      <div className="home-list-photo">
        {CATEGORIES.map(({ key, title, background }) => <img key={key} src={background} alt={key === active ? title : ''} data-shown={key === active} />)}
      </div>
      <ol className="m-0 flex list-none flex-col gap-3 p-0">
        {CATEGORIES.map(({ key, title }, index) => (
          <li key={key} data-active={key === active}>
            <button type="button" aria-pressed={key === active} onClick={() => onChoose(key)}>
              <CategoryIcon category={key} />
              <span><span aria-hidden="true" className="orbit-number">{orbitNumber(index)} </span>{title}</span>
            </button>
          </li>
        ))}
      </ol>
      <p className="m-0 pt-6 text-center text-xs opacity-75">{TAGLINE}</p>
    </div>
  );
}
