import { CloseOutlined, PlusOutlined, SearchOutlined } from '@ant-design/icons';
import { Button, Tooltip } from 'antd';
import { Link } from 'react-router';
import { appConfig } from '@/config/env';
import { UserMenu } from '@/domains/authentication/components/UserMenu';
import { NotificationBell } from '@/domains/notifications/components/NotificationBell';
import { BrandLogo } from '../BrandMark';
import type { NavPosition } from '../navigation/navigationModel';
import type { ShellNavigation } from '../navigation/useNavigation';
import { OrganizationMenu } from '../sidebar/SidebarBrand';
import { orbitTitle } from './orbitMenuData';

const ORDERS_ROUTE = '/sales/orders';

interface ModernHeaderProps {
  readonly navigation: ShellNavigation;
  readonly menuId: string;
  readonly menuOpen: boolean;
  readonly onToggleMenu: () => void;
  readonly onSearch: () => void;
}

/** Orbit mark of the menu button. */
function MenuIcon() {
  return (
    <svg viewBox="0 0 20 20" aria-hidden="true" className="size-[18px]" fill="none" stroke="currentColor" strokeWidth="1.4">
      <circle cx="10" cy="10" r="7.2" /><circle cx="10" cy="10" r="2.6" fill="currentColor" stroke="none" />
      <circle cx="15.2" cy="4.9" r="2" fill="currentColor" stroke="none" />
    </svg>
  );
}

/** Middle of the header: where the user is or, with the menu open, how to close it. */
function HeaderStatus({ position, menuOpen }: { readonly position: NavPosition | undefined; readonly menuOpen: boolean }) {
  const place = position && [...new Set([orbitTitle(position.module), position.group.title])].join(' • ');
  return (
    <div className="modern-status">
      {(menuOpen || place) && <span aria-hidden="true" className="modern-status-dot" />}
      {menuOpen ? <span><strong>AURA ORBIT NAV</strong> • PRESS <kbd>ESC</kbd> TO CLOSE</span> : <strong>{place}</strong>}
    </div>
  );
}

/** Opens the customer orders; only for users who have them in their menu. */
function BespokeOrderButton({ navigation }: { readonly navigation: ShellNavigation }) {
  const owner = navigation.modules.find((module) => module.groups.some((group) => group.pages.some((page) => page.route === ORDERS_ROUTE)));
  if (!owner) return null;
  return <Button type="text" icon={<PlusOutlined />} className="hidden! font-semibold! lg:inline-flex!" onClick={() => navigation.open(ORDERS_ROUTE, owner.key)}>Bespoke Order</Button>;
}

/** Header of the Modern theme: menu button, logo and organisation, status, search, orders, notifications and user. */
export function ModernHeader({ navigation, menuId, menuOpen, onToggleMenu, onSearch }: ModernHeaderProps) {
  return (
    <header className="modern-header">
      <div className="flex min-w-0 items-center gap-2">
        <Tooltip title={menuOpen ? '' : 'Menu (Alt+M)'} placement="bottomLeft">
          <button type="button" className="modern-menu-button" aria-label={menuOpen ? 'Close menu' : 'Open menu'} aria-expanded={menuOpen} aria-controls={menuOpen ? menuId : undefined} onClick={onToggleMenu}>
            {menuOpen ? <CloseOutlined /> : <MenuIcon />}<span className="hidden sm:inline">{menuOpen ? 'Close' : 'Menu'}</span>
          </button>
        </Tooltip>
        <Link to="/" aria-label={`${appConfig.appName} home`} className="flex shrink-0 rounded-md focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-primary"><BrandLogo size={48} /></Link>
        <div className="flex min-w-0 max-w-60"><OrganizationMenu /></div>
      </div>
      <HeaderStatus position={navigation.position} menuOpen={menuOpen} />
      <div className="flex shrink-0 items-center justify-end gap-1">
        <Tooltip title="Search (Ctrl K)"><Button type="text" aria-label="Search pages" icon={<SearchOutlined />} onClick={onSearch} /></Tooltip>
        <NotificationBell />
        <BespokeOrderButton navigation={navigation} />
        <div className="w-11"><UserMenu compact popup="below" /></div>
      </div>
    </header>
  );
}
