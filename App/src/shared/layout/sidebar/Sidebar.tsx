import { Skeleton } from 'antd';
import { UserMenu } from '@/domains/authentication/components/UserMenu';
import { SIDEBAR_WIDTH } from '@/shared/theme/theme';
import { SETTINGS_MODULE_CODE } from '../navigation/menuGroups';
import type { ShellNavigation } from '../navigation/useNavigation';
import { CollapsedMenu } from './CollapsedMenu';
import { SidebarBrand } from './SidebarBrand';
import { SidebarItem } from './SidebarItem';
import { SidebarSearch } from './SidebarSearch';
import { SidebarSections } from './SidebarSections';

interface SidebarProps {
  readonly navigation: ShellNavigation;
  readonly collapsed: boolean;
  readonly onSearch: () => void;
  /** Collapses or expands the sidebar; not given in the phone drawer. */
  readonly onToggle?: () => void;
  /** Called after a page was chosen (closes the phone drawer). */
  readonly onOpened?: () => void;
}

/** The groups of the settings module stay at the bottom, outside the scrolling part. */
function SettingsItems({ navigation, collapsed, onOpened }: Pick<SidebarProps, 'navigation' | 'collapsed' | 'onOpened'>) {
  const { modules, position } = navigation;
  const settings = modules.find((module) => module.key === SETTINGS_MODULE_CODE);
  if (!settings) return null;
  return (
    <nav aria-label={settings.title} className="flex shrink-0 flex-col gap-0.5 py-2">
      {settings.groups.map((group) => (
        <SidebarItem key={group.key} group={group} moduleKey={settings.key} active={group.key === position?.group.key} collapsed={collapsed} onOpened={onOpened} />
      ))}
    </nav>
  );
}

/**
 * The only navigation panel (docs/UI/reference/leftnavigator.png): logo, name and organisation, search, modules with
 * their groups, settings and user. The phone drawer shows it as well.
 */
export function Sidebar({ navigation, collapsed, onSearch, onToggle, onOpened }: SidebarProps) {
  const { modules, position, open, loading } = navigation;
  const main = modules.filter((module) => module.key !== SETTINGS_MODULE_CODE);
  return (
    <div className="flex h-full shrink-0 flex-col border-r border-rail-line bg-rail" style={{ width: collapsed ? SIDEBAR_WIDTH.collapsed : SIDEBAR_WIDTH.expanded }}>
      <SidebarBrand collapsed={collapsed} onToggle={onToggle} />
      <SidebarSearch collapsed={collapsed} onOpen={onSearch} />
      <nav aria-label="Main navigation" className="sidebar-menu min-h-0 flex-1 overflow-y-auto overflow-x-hidden pb-2">
        {loading && <Skeleton active title={false} paragraph={{ rows: 6 }} className="px-4 pt-4" />}
        {collapsed ? <CollapsedMenu modules={main} position={position} open={open} /> : <SidebarSections modules={main} position={position} onOpened={onOpened} />}
      </nav>
      <SettingsItems navigation={navigation} collapsed={collapsed} {...(onOpened ? { onOpened } : {})} />
      <UserMenu compact={collapsed} popup={onToggle ? 'beside' : 'above'} />
    </div>
  );
}
