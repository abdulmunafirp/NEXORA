import '@fontsource-variable/playfair-display';
import { LandingCategories } from '../components/LandingCategories';
import { LandingHeader } from '../components/LandingHeader';
import { LandingHero } from '../components/LandingHero';
import { LANDING_BACKGROUND } from '../models/landingContent';

const BACKGROUND = { backgroundImage: `url(${LANDING_BACKGROUND})`, backgroundSize: 'cover', backgroundPosition: 'center' } as const;

/**
 * Public landing page, a copy of docs/UI/reference/application_landing_page.jpeg with the client logo. Everything is
 * static except Sign In, which opens the login page.
 */
export default function LandingPage() {
  return (
    <div className="reference-scale landing flex min-h-screen flex-col">
      <LandingHeader />
      <main className="landing-gutter flex flex-1 flex-col" style={BACKGROUND}>
        <LandingHero />
        <LandingCategories />
      </main>
    </div>
  );
}
