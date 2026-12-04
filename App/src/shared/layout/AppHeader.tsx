import { MenuFoldOutlined, MenuOutlined, MenuUnfoldOutlined } from '@ant-design/icons';
import { Button, Layout, Typography } from 'antd';
import { useLocation } from 'react-router';
import { findRouteByPath } from '@/app/router/routeConfig';
import { UserMenu } from '@/domains/authentication/components/UserMenu';
import { NotificationBell } from '@/domains/notifications/components/NotificationBell';
import { OrganizationSwitcher } from '@/domains/profile/components/OrganizationSwitcher';

interface AppHeaderProps {
  /** Phone layout: the button opens the navigation drawer instead of collapsing the side panel. */
  readonly mobile: boolean;
  readonly collapsed: boolean;
  readonly onToggleNavigation: () => void;
}

function NavigationToggle({ mobile, collapsed, onToggleNavigation }: AppHeaderProps) {
  if (mobile) {
    return <Button type="text" aria-label="Open navigation" icon={<MenuOutlined />} onClick={onToggleNavigation} />;
  }
  return (
    <Button type="text" aria-label={collapsed ? 'Expand navigation' : 'Collapse navigation'}
      icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />} onClick={onToggleNavigation} />
  );
}

/**
 * Header: navigation toggle, page title, organisation and user menu. On phones the padding tightens and the title is
 * left to the page itself (every page shows it), so the organisation and user menu keep their room.
 */
export function AppHeader(props: AppHeaderProps) {
  const { pathname } = useLocation();
  const title = findRouteByPath(pathname)?.label ?? '';
  return (
    <Layout.Header className="flex items-center gap-2 border-b border-line sm:gap-3" style={props.mobile ? { paddingInline: 12 } : undefined}>
      <NavigationToggle {...props} />
      {!props.mobile && <Typography.Text strong className="min-w-0 truncate text-base">{title}</Typography.Text>}
      <div className="ml-auto flex min-w-0 items-center gap-2">
        <NotificationBell />
        <OrganizationSwitcher />
        <UserMenu />
      </div>
    </Layout.Header>
  );
}
