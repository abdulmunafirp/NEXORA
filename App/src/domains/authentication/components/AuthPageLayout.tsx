import { ConfigProvider, Typography } from 'antd';
import type { ReactNode } from 'react';
import { appConfig } from '@/config/env';
import { brandColors } from '@/shared/theme/theme';
import { AuthBrandPanel, AuthSideRail, BrandMonogram } from './AuthBrandPanel';

interface AuthPageLayoutProps {
  readonly title: string;
  readonly subtitle?: string;
  readonly children: ReactNode;
}

const COPYRIGHT = `© ${new Date().getFullYear()} ${appConfig.appName}. All rights reserved.`;

/** Background photo served from public/branding (replaceable per client without a rebuild, like the logo). */
const PAGE_STYLE = {
  backgroundColor: brandColors.canvas,
  backgroundImage: `url(${import.meta.env.BASE_URL}branding/login-background.jpeg)`,
  backgroundSize: 'cover',
} as const;

/** Navy primary colour and compact large controls on the sign-in pages (fields and button 40 px high). */
const AUTH_THEME = {
  token: { colorPrimary: brandColors.primaryDeep, controlHeightLG: 40, fontSizeLG: 14 },
  components: { Input: { paddingInlineLG: 12 } },
} as const;

/** Phones and tablets (the brand panel is hidden there): monogram and name above the form. */
function CompactBrand() {
  return (
    <div className="mb-6 flex items-center justify-center gap-3 lg:hidden">
      <BrandMonogram className="text-4xl" />
      <span className="text-3xl font-semibold" style={{ color: brandColors.primaryDeep }}>{appConfig.appName}</span>
    </div>
  );
}

function FormHeading({ title, subtitle }: Pick<AuthPageLayoutProps, 'title' | 'subtitle'>) {
  return (
    <div className="mb-8 flex flex-col items-center text-center">
      <Typography.Title level={1} className="mb-2! text-[22px]!" style={{ color: brandColors.primaryDeep }}>{title}</Typography.Title>
      {subtitle && <Typography.Paragraph type="secondary" className="mb-4! text-xs!">{subtitle}</Typography.Paragraph>}
      <span className="block h-0.5 w-20" style={{ background: brandColors.accent }} />
    </div>
  );
}

/**
 * Sign-in and forced password-change pages (layout after docs/sample-login.jpeg): background photo, navy rail on the
 * left edge, brand name and tagline (desktop) and a white form card on the right, copyright at the bottom right.
 * Phones show only the card with a compact brand above the heading.
 */
export function AuthPageLayout({ title, subtitle, children }: AuthPageLayoutProps) {
  return (
    <ConfigProvider theme={AUTH_THEME}>
      <main className="auth-page flex min-h-screen" style={PAGE_STYLE}>
        <AuthSideRail />
        <div className="flex min-w-0 flex-1 flex-col">
          <div className="flex flex-1 items-center justify-center gap-10 px-4 py-8 sm:px-8 lg:justify-between lg:px-16 xl:px-24">
            <AuthBrandPanel />
            <section className="w-full max-w-[450px] rounded-lg border border-line bg-white/95 px-6 py-10 shadow-[0_24px_64px_-24px_rgba(14,39,64,0.35)] sm:px-12 sm:py-14">
              <CompactBrand />
              <FormHeading title={title} {...(subtitle ? { subtitle } : {})} />
              {children}
            </section>
          </div>
          <footer className="px-6 pb-5 text-center text-xs text-ink-muted sm:text-right lg:px-24">{COPYRIGHT}</footer>
        </div>
      </main>
    </ConfigProvider>
  );
}
