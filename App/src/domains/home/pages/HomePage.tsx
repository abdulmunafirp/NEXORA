import '@/styles/publicHome.css';
import { appConfig } from '@/config/env';
import { useViewport } from '@/shared/layout/useViewport';
import { AboutPage } from '../components/AboutPage';
import { CollectionsList } from '../components/CollectionsList';
import { CollectionsStage, type CollectionsProps } from '../components/CollectionsStage';
import { ContactPage } from '../components/ContactPage';
import { HomeBackdrop } from '../components/HomeBackdrop';
import { HomeHeader } from '../components/HomeHeader';
import { HomeSlides } from '../components/HomeSlides';
import { SlideNavigation } from '../components/SlideNavigation';
import { useCategoryRotation } from '../hooks/useCategoryRotation';
import { useHomeView } from '../hooks/useHomeView';
import { usePageScroll } from '../hooks/usePageScroll';
import type { HomeView } from '../models/homeContent';

function HomeContent({ view, ...collections }: CollectionsProps & { readonly view: HomeView }) {
  const { isDesktop } = useViewport();
  if (view === 'about') return <AboutPage />;
  if (view === 'contacts') return <ContactPage />;
  return isDesktop ? <CollectionsStage {...collections} /> : <CollectionsList {...collections} />;
}

/**
 * Public homepage: jewellery collections in the look of the Modern theme's menu (shared/layout/aura), as a page of its
 * own. Scrolling slides from Collections to Contacts and About. The photo behind the page follows the category, which changes by itself or by choice. The menu's styles are shared; its content and navigation are not. Sign In opens the login page.
 */
export default function HomePage() {
  const view = useHomeView();
  const { category, choose } = useCategoryRotation(view === 'collections');
  const root = usePageScroll(view);
  return (
    <div ref={root} className="public-home" data-view={view}>
      <HomeBackdrop category={category} />
      <HomeHeader view={view} />
      <main className="home-main">
        <h1 className="sr-only">{appConfig.appName} {appConfig.appTagline}</h1>
        <HomeSlides view={view}>{(slide) => <HomeContent view={slide} active={category} onChoose={choose} />}</HomeSlides>
      </main>
      <SlideNavigation view={view} />
    </div>
  );
}
