import { useLocation } from 'react-router';
import { HOME_LINKS, type HomeView } from '../models/homeContent';

/** The view named in the address (`/#about`), so that it can be linked to and the browser's Back button works. */
export function useHomeView(): HomeView {
  const { hash } = useLocation();
  return HOME_LINKS.find((link) => link.hash === hash)?.view ?? 'collections';
}
