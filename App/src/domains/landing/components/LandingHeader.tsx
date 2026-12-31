import { Button } from 'antd';
import { useNavigate } from 'react-router';
import { appConfig } from '@/config/env';
import { BrandLogo } from '@/shared/layout/BrandMark';
import { landingColors, NAV_LABELS, u } from '../models/landingContent';
import { BagIcon, SearchIcon } from './LandingIcons';

const BUTTON = { height: u(33), paddingInline: u(14), borderRadius: u(6), fontSize: u(14.1) } as const;

function Brand() {
  return (
    <span className="flex items-center" style={{ gap: u(10) }}>
      <BrandLogo size={u(50)} />
      <span className="font-semibold" style={{ fontSize: u(20), color: landingColors.title }}>{appConfig.appName}</span>
    </span>
  );
}

/** Icons, sign-in and cart. Only Sign In does anything; the rest is static by requirement. */
function HeaderActions() {
  const navigate = useNavigate();
  return (
    <div className="flex items-center" style={{ gap: u(14), color: landingColors.icon }}>
      <span className="flex items-center" style={{ gap: u(21), marginRight: u(10) }}><SearchIcon size={18} /><BagIcon size={18} /></span>
      <Button type="primary" className="font-medium" style={{ ...BUTTON, background: landingColors.button, boxShadow: 'none' }} onClick={() => void navigate('/login')}>Sign In</Button>
      <span className="flex items-center whitespace-nowrap border bg-white/50 font-medium" style={{ ...BUTTON, borderColor: landingColors.outline, color: landingColors.title }}>View Cart</span>
    </div>
  );
}

/** Header of the reference: logo, five static labels, two icons, Sign In and View Cart. Below `lg` the labels move to a second row. */
export function LandingHeader() {
  return (
    <header className="landing-gutter flex flex-wrap items-center justify-between gap-y-3 border-b py-3 lg:flex-nowrap lg:py-0"
      style={{ minHeight: u(76), background: landingColors.header, borderColor: landingColors.headerLine }}>
      <Brand />
      <ul className="order-last m-0 flex w-full list-none justify-between p-0 sm:justify-center sm:gap-7 lg:order-none lg:w-auto lg:gap-[calc(var(--u)*28)]"
        style={{ fontSize: u(14.5), color: landingColors.title }}>
        {NAV_LABELS.map((label) => <li key={label}>{label}</li>)}
      </ul>
      <HeaderActions />
    </header>
  );
}
