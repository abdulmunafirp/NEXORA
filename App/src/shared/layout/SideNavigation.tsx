import { Menu, Skeleton, type MenuProps } from 'antd';
import { useLocation, useNavigate } from 'react-router';
import { isImplementedRoute } from '@/app/router/routeConfig';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import type { MenuNode } from '@/domains/authentication/models/permissionModels';
import { MENU_ICONS } from './menuIcons';

type MenuItem = Required<MenuProps>['items'][number];

const groupKey = (node: MenuNode) => `group:${node.code}`;

/**
 * Converts the server menu (already filtered to the user's permissions) into menu items. Items whose route this
 * frontend build does not implement are left out, and so is a group that ends up empty.
 */
function toItems(nodes: readonly MenuNode[]): MenuItem[] {
  return nodes.flatMap((node): MenuItem[] => {
    const icon = node.icon ? MENU_ICONS[node.icon] : undefined;
    if (node.route) {
      return isImplementedRoute(node.route) ? [{ key: node.route, icon, label: node.title }] : [];
    }
    const children = toItems(node.children);
    return children.length > 0 ? [{ key: groupKey(node), icon, label: node.title, children }] : [];
  });
}

function groupKeys(nodes: readonly MenuNode[]): string[] {
  return nodes.filter((node) => !node.route).flatMap((node) => [groupKey(node), ...groupKeys(node.children)]);
}

/** Main navigation from the user's effective menu; reloaded after sign-in and organisation switch. */
export function SideNavigation() {
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const { status, menu } = usePermissions();
  if (status === 'loading' && menu.length === 0) {
    return <Skeleton active title={false} paragraph={{ rows: 4 }} className="px-4 pt-2" />;
  }

  const openKeys = groupKeys(menu);
  return (
    <Menu
      key={openKeys.join('|')}
      theme="dark"
      mode="inline"
      selectedKeys={[pathname]}
      defaultOpenKeys={openKeys}
      items={toItems(menu)}
      onClick={({ key }) => void navigate(key)}
    />
  );
}
