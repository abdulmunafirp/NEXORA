import { Link } from 'react-router';
import { HOME_LINKS, type HomeView } from '../models/homeContent';

/** Dots at the right edge, one for each page, and on the first page the hint to scroll. */
export function SlideNavigation({ view }: { readonly view: HomeView }) {
  const [first, second] = HOME_LINKS;
  return (
    <>
      <nav aria-label="Pages" className="home-dots">
        {HOME_LINKS.map((link) => (
          <Link key={link.view} to={{ pathname: '/', hash: link.hash }} aria-label={`${link.label} page`} title={link.label} aria-current={link.view === view ? 'page' : undefined} />
        ))}
      </nav>
      {view === first?.view && second && (
        <Link to={{ pathname: '/', hash: second.hash }} className="home-scroll-hint"><span aria-hidden="true" />Scroll Down</Link>
      )}
    </>
  );
}
