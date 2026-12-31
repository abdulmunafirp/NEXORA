import { CATEGORIES, type CategoryKey } from '../models/homeContent';

/** The photo of the chosen category behind the whole page, faded over when another one is chosen. */
export function HomeBackdrop({ category }: { readonly category: CategoryKey }) {
  return (
    <div aria-hidden="true" className="home-backdrop">
      {CATEGORIES.map(({ key, background }) => (
        <img key={key} src={background} alt="" fetchPriority={key === category ? 'high' : 'low'} data-category={key} data-shown={key === category} />
      ))}
    </div>
  );
}
