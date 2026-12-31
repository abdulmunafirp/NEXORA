import { AppstoreOutlined } from '@ant-design/icons';
import { ConfigProvider, Menu } from 'antd';
import { sidebarMenuTheme } from '@/shared/theme/theme';
import { MENU_ICONS } from '../menuIcons';
import type { NavModule, NavPosition } from '../navigation/navigationModel';
import type { ShellNavigation } from '../navigation/useNavigation';

interface CollapsedMenuProps {
  readonly modules: readonly NavModule[];
  readonly position: NavPosition | undefined;
  readonly open: ShellNavigation['open'];
}

const iconOf = (icon: string | null) => (icon && MENU_ICONS[icon]) || <AppstoreOutlined />;

/** A module lists its groups in a popup; a single group is opened directly. */
function toItem({ key, title, icon, groups }: NavModule) {
  const [only, ...others] = groups;
  if (only && others.length === 0) return { key: only.key, label: only.title, icon: iconOf(only.icon) };
  return { key, label: title, icon: iconOf(icon), children: groups.map((group) => ({ key: group.key, label: group.title })) };
}

/** Collapsed sidebar: one icon per module. */
export function CollapsedMenu({ modules, position, open }: CollapsedMenuProps) {
  const openGroup = (key: string) => {
    const module = modules.find((candidate) => candidate.groups.some((group) => group.key === key));
    const page = module?.groups.find((group) => group.key === key)?.pages[0];
    if (module && page) open(page.route, module.key);
  };
  return (
    <ConfigProvider theme={sidebarMenuTheme}>
      <Menu mode="inline" inlineCollapsed items={modules.map(toItem)} selectedKeys={position ? [position.group.key] : []} onClick={({ key }) => openGroup(key)} style={{ borderInlineEnd: 0 }} />
    </ConfigProvider>
  );
}
