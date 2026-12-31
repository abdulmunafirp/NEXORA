import { OrbitRings } from '@/shared/layout/aura/OrbitRings';
import { CATEGORIES, type CategoryKey } from '../models/homeContent';
import { CategoryNode } from './CategoryNode';
import { HomeHub } from './HomeHub';

const IMAGES = CATEGORIES.map(({ image }) => image);

export interface CollectionsProps {
  readonly active: CategoryKey;
  readonly onChoose: (key: CategoryKey) => void;
}

/** Desktop: the orbit of categories; the chosen one is shown in its centre and as the background of the page. */
export function CollectionsStage({ active, onChoose }: CollectionsProps) {
  const activeIndex = CATEGORIES.findIndex((category) => category.key === active);
  const category = CATEGORIES[activeIndex];
  if (!category) return null;
  return (
    <div className="home-collections">
      <div className="orbit-stage">
        <OrbitRings count={CATEGORIES.length} activeIndex={activeIndex} />
        <HomeHub images={IMAGES} shown={category.image} title={category.title} circleText={`${category.title} • Your Own Aura • `} />
        <ol className="m-0 list-none p-0">
          {CATEGORIES.map((entry, index) => (
            <CategoryNode key={entry.key} category={entry} index={index} active={index === activeIndex} onChoose={onChoose} />
          ))}
        </ol>
      </div>
    </div>
  );
}
