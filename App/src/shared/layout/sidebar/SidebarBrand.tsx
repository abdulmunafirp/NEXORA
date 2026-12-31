import { MenuFoldOutlined, MenuUnfoldOutlined } from '@ant-design/icons';
import { Button, Dropdown } from 'antd';
import { Link } from 'react-router';
import { appConfig } from '@/config/env';
import { useOrganizationSwitch } from '@/domains/profile/hooks/useOrganizationSwitch';
import { BrandLogo } from '../BrandMark';

const NAME_BLOCK = 'flex min-w-0 flex-1 items-center gap-1 rounded-md px-1.5 py-1 text-left';

/** Up and down arrows: another organisation can be chosen. */
function SwitchIcon() {
  return (
    <svg viewBox="0 0 16 16" aria-hidden="true" className="size-4 shrink-0" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round">
      <path d="m5 6 3-3 3 3M5 10l3 3 3-3" />
    </svg>
  );
}

/** Client name with its tagline below (active organisation in the tooltip); a menu when another organisation can be chosen. */
export function OrganizationMenu() {
  const { active, activeId, options, canSwitch, busy, change } = useOrganizationSwitch();
  const names = (
    <span className="flex min-w-0 flex-1 flex-col" title={active?.name}>
      <span className="truncate text-[18px] font-semibold leading-[22px] text-ink">{appConfig.appName}</span>
      <span className="min-h-4 truncate text-xs leading-4 text-rail-label">{appConfig.appTagline ?? active?.name}</span>
    </span>
  );
  if (!canSwitch) return <div className={NAME_BLOCK}>{names}</div>;
  const items = options.map((option) => ({ key: option.value, label: option.label, disabled: option.disabled }));
  return (
    <Dropdown trigger={['click']} disabled={busy} menu={{ items, selectedKeys: [activeId], onClick: ({ key }) => { if (key !== activeId) void change(key); } }}>
      <button type="button" aria-label={`Active organisation: ${active?.name ?? ''}. Change organisation`}
        className={`${NAME_BLOCK} cursor-pointer text-rail-label hover:bg-rail-hover focus-visible:outline-2 focus-visible:outline-brand-primary`}>
        {names}
        <SwitchIcon />
      </button>
    </Dropdown>
  );
}

interface SidebarBrandProps {
  readonly collapsed: boolean;
  /** Collapses or expands the sidebar; not given in the phone drawer. */
  readonly onToggle?: (() => void) | undefined;
}

/** Top of the sidebar: logo (opens the dashboard), client name, collapse button. */
export function SidebarBrand({ collapsed, onToggle }: SidebarBrandProps) {
  return (
    <div className={`flex shrink-0 items-center pt-3 ${collapsed ? 'flex-col gap-2' : 'gap-1 pl-4 pr-2'}`}>
      <Link to="/" aria-label={`${appConfig.appName} home`} className="flex shrink-0 rounded-md focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-primary"><BrandLogo size={42} /></Link>
      {!collapsed && <OrganizationMenu />}
      {onToggle && (
        <Button type="text" size="small" aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'} aria-expanded={!collapsed} className="shrink-0"
          icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />} onClick={onToggle} />
      )}
    </div>
  );
}
