import { ConfigProvider, Typography } from 'antd';
import type { ReactNode } from 'react';
import { appConfig } from '@/config/env';
import { BrandLogo } from '@/shared/layout/BrandMark';
import { AuthBrandPanel } from './AuthBrandPanel';
import { AUTH_THEME } from './authTheme';

interface AuthPageLayoutProps {
  readonly title: string;
  readonly subtitle?: string;
  readonly children: ReactNode;
}

const COPYRIGHT = `© ${new Date().getFullYear()} NEXORA. All rights reserved.`;

function FormHeading({ title, subtitle }: Pick<AuthPageLayoutProps, 'title' | 'subtitle'>) {
  return (
    <div className="mb-8 flex flex-col items-center text-center">
      <BrandLogo variant="gold" alt={appConfig.appName} size={64} />
      <Typography.Title level={1} className="mb-1! mt-7! text-[26px]!">{title}</Typography.Title>
      {subtitle && <Typography.Text type="secondary">{subtitle}</Typography.Text>}
    </div>
  );
}

/**
 * Password and first-time setup pages (layout after docs/UI/reference/login_page.jpeg): product panel on the
 * left half, the form centred on white on the right. Tablets and phones show the form only.
 */
export function AuthPageLayout({ title, subtitle, children }: AuthPageLayoutProps) {
  return (
    <ConfigProvider theme={AUTH_THEME}>
      <main className="reference-scale flex min-h-screen bg-white">
        <AuthBrandPanel />
        <div className="flex min-w-0 flex-1 flex-col">
          <div className="flex flex-1 items-center justify-center px-4 py-10 sm:px-8">
            <section className="w-full max-w-[364px]">
              <FormHeading title={title} {...(subtitle ? { subtitle } : {})} />
              {children}
            </section>
          </div>
          <footer className="px-6 pb-6 text-center text-xs text-ink-muted">{COPYRIGHT}</footer>
        </div>
      </main>
    </ConfigProvider>
  );
}
