import type { CSSProperties, ReactNode } from 'react';
import { HOME_LINKS, SLIDE_MS, type HomeView } from '../models/homeContent';

interface HomeSlidesProps {
  readonly view: HomeView;
  readonly children: (view: HomeView) => ReactNode;
}

/** The pages below each other, each as large as the screen; changing the view slides them. Only the shown one can be used. */
export function HomeSlides({ view, children }: HomeSlidesProps) {
  const current = HOME_LINKS.findIndex((link) => link.view === view);
  return HOME_LINKS.map((link, index) => (
    <div
      key={link.view}
      className="home-slide"
      data-view={link.view}
      data-shown={index === current}
      inert={index !== current}
      style={{ '--offset': index - current, '--slide': `${SLIDE_MS}ms` } as CSSProperties}
    >
      {children(link.view)}
    </div>
  ));
}
