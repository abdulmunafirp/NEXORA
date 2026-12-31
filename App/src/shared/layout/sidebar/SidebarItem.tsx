import { AppstoreOutlined } from '@ant-design/icons';
import { Tooltip } from 'antd';
import { useEffect, useRef } from 'react';
import { Link } from 'react-router';
import { MENU_ICONS } from '../menuIcons';
import type { NavGroup } from '../navigation/navigationModel';
import type { NavigationState } from '../navigation/useNavigation';

const ROW = 'mx-2.5 flex h-[30px] shrink-0 items-center gap-2.5 rounded-md border text-[14.5px] transition-colors duration-150 focus-visible:outline-2 focus-visible:outline-brand-primary';
const SELECTED = 'border-rail-line bg-rail-active! font-medium shadow-xs';
const IDLE = 'border-transparent hover:bg-rail-hover!';

interface SidebarItemProps {
  readonly group: NavGroup;
  readonly moduleKey: string;
  readonly active: boolean;
  /** Icon only, the name in a tooltip. */
  readonly collapsed?: boolean;
  readonly onOpened?: (() => void) | undefined;
}

/** A group: opens its first page; its pages are the workspace tabs. The selected one is kept in sight. */
export function SidebarItem({ group, moduleKey, active, collapsed = false, onOpened }: SidebarItemProps) {
  const ref = useRef<HTMLAnchorElement>(null);
  useEffect(() => { // braces: newer browsers return a promise here, which React would take for a cleanup function
    if (active) void ref.current?.scrollIntoView({ block: 'nearest' });
  }, [active]);
  return (
    <Tooltip title={collapsed ? group.title : ''} placement="right">
      <Link ref={ref} to={group.pages[0]?.route ?? '/'} state={{ module: moduleKey } satisfies NavigationState} onClick={onOpened} aria-label={group.title} aria-current={active ? 'true' : undefined}
        className={`${ROW} ${active ? SELECTED : IDLE} ${collapsed ? 'justify-center' : 'px-2.5'}`} style={{ color: active ? 'var(--color-ink)' : 'var(--color-rail-ink)' }}>
        <span aria-hidden="true" className="text-base leading-none">{(group.icon && MENU_ICONS[group.icon]) || <AppstoreOutlined />}</span>
        {!collapsed && <span className="truncate">{group.title}</span>}
      </Link>
    </Tooltip>
  );
}
