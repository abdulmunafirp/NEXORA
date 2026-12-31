import { u } from '@/shared/layout/referenceScale';
import { useNextVersionNotice } from '../hooks/useNextVersionNotice';
import { LanguageMenu } from './LanguageMenu';
import { GoogleLogo, MicrosoftLogo } from './LoginIcons';

/**
 * Parts of docs/UI/reference/login_page.jpeg that have no function yet. Provider sign-in, support and account creation
 * announce the next version when clicked; the policies are plain text on purpose. The language menu works.
 */

const POLICIES = ['Privacy Policy', 'Terms of Service', 'Cookie Settings'] as const;

const PROVIDERS = [
  { label: 'Sign in with Microsoft', logo: <MicrosoftLogo /> },
  { label: 'Sign in with Google', logo: <GoogleLogo /> },
] as const;

const PROVIDER_STYLE = { height: u(34), gap: u(7), borderRadius: u(7), fontSize: u(13.6), color: '#0c1226', border: '1px solid #cfd2da' } as const;

const FOCUS = 'cursor-pointer focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-primary';

/** Text that works like a link and announces the feature. */
function FeatureLink({ label, feature }: { readonly label: string; readonly feature: string }) {
  const announce = useNextVersionNotice();
  return <button type="button" className={`${FOCUS} rounded-sm text-brand-primary underline-offset-4 hover:underline`} onClick={() => announce(feature)}>{label}</button>;
}

/** Language and support (top right). */
export function LoginTopBar() {
  return (
    <header className="flex items-center justify-end" style={{ padding: `${u(32)} ${u(34)} 0`, gap: u(11), fontSize: u(13.1), lineHeight: u(20), color: '#1b2030' }}>
      <LanguageMenu />
      <FeatureLink label="Need help? Support" feature="Support" />
    </header>
  );
}

/** Sign-in with another provider. */
export function LoginProviders() {
  const announce = useNextVersionNotice();
  return (
    <div className="flex flex-col" style={{ gap: u(11.5) }}>
      {PROVIDERS.map(({ label, logo }) => (
        <button key={label} type="button" className={`${FOCUS} flex items-center justify-center bg-white font-medium transition-colors duration-150 hover:bg-canvas`} style={PROVIDER_STYLE} onClick={() => announce(label)}>
          {logo}
          <span>{label}</span>
        </button>
      ))}
    </div>
  );
}

export function LoginDivider() {
  return (
    <div className="flex items-center" style={{ gap: u(11), margin: `${u(19)} 0 ${u(20)}`, fontSize: u(13.1), lineHeight: u(20), color: '#6b6d71' }}>
      <span className="h-px flex-1 bg-line" />
      or sign in with email
      <span className="h-px flex-1 bg-line" />
    </div>
  );
}

export function CreateAccount() {
  return (
    <p className="text-center" style={{ margin: `${u(12)} 0 0`, fontSize: u(13.1), lineHeight: u(20), color: '#1b2030' }}>
      Don&apos;t have an account? <FeatureLink label="Create an account" feature="Create an account" />
    </p>
  );
}

export function LoginFooter() {
  return (
    <footer className="flex flex-wrap justify-center" style={{ padding: `0 ${u(16)} ${u(32)}`, gap: `0 ${u(15)}`, fontSize: u(11.2), lineHeight: u(18), color: '#74757a' }}>
      {POLICIES.map((policy) => <span key={policy}>{policy}</span>)}
    </footer>
  );
}
