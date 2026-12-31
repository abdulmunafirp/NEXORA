import { Link } from 'react-router';
import { appConfig } from '@/config/env';
import { HOME_LINKS, type HomeView } from '../models/homeContent';

/** The client's logo from yoajewel.com, in white for dark backgrounds. */
const LOGO = `${import.meta.env.BASE_URL}branding/yoa-wordmark-light.webp`;

/** Brand on the left; Collections, Contacts, About and Sign In at the top right. */
export function HomeHeader({ view }: { readonly view: HomeView }) {
  return (
    <header className="home-header">
      <Link to="/" aria-label={`${appConfig.appName} home`} className="home-brand">
        <img src={LOGO} alt="" width={417} height={336} />
      </Link>
      <nav aria-label="Main navigation" className="home-links">
        {HOME_LINKS.map((link) => (
          <Link key={link.view} to={{ pathname: '/', hash: link.hash }} aria-current={link.view === view ? 'page' : undefined}>{link.label}</Link>
        ))}
        <Link to="/login" className="home-sign-in">Sign In</Link>
      </nav>
    </header>
  );
}
