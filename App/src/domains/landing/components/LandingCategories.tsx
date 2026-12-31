import { CATEGORIES, landingColors, u, type LandingCategory } from '../models/landingContent';
import { ArrowIcon } from './LandingIcons';

function CategoryCard({ category }: { readonly category: LandingCategory }) {
  const { pill } = category;
  return (
    <article className="relative flex items-center border shadow-md" style={{ height: u(92), paddingInline: u(18), gap: u(14), borderRadius: u(11), background: category.background, borderColor: category.border }}>
      <img src={category.image} alt="" className="block shrink-0" style={{ width: u(56), height: u(56), borderRadius: u(8) }} />
      <div>
        <h2 className="m-0 font-semibold" style={{ fontSize: u(17.5), lineHeight: 1.4, color: landingColors.title }}>{category.title}</h2>
        <p className="m-0 flex items-center" style={{ gap: u(5), fontSize: u(13), lineHeight: 1.6, color: landingColors.muted }}>{category.link}<ArrowIcon size={10} /></p>
      </div>
      <span className="absolute inline-flex items-center rounded-full border" style={{ top: u(11), right: u(11), height: u(21), paddingInline: u(7), fontSize: u(11.5), color: pill.text, background: pill.background, borderColor: pill.border }}>{category.styles}</span>
    </article>
  );
}

/** The four category cards at the bottom of the reference; static. */
export function LandingCategories() {
  return (
    <section aria-label="Categories" className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4" style={{ gap: u(21), paddingBottom: u(41) }}>
      {CATEGORIES.map((category) => <CategoryCard key={category.title} category={category} />)}
    </section>
  );
}
