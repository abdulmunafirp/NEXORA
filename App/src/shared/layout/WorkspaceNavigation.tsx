import { Tabs } from 'antd';
import type { NavPosition } from './navigation/navigationModel';

interface WorkspaceTabsProps {
  readonly position: NavPosition;
  readonly onOpen: (route: string) => void;
}

/** The pages of the group chosen in the sidebar as horizontal tabs; each tab opens the existing page at its own address. */
export function WorkspaceTabs({ position, onOpen }: WorkspaceTabsProps) {
  const { group, page } = position;
  return (
    <div className="workspace-tabs shrink-0 border-b border-rail-line bg-rail px-3 sm:px-4 md:px-6">
      <Tabs aria-label={group.title} activeKey={page.route} onChange={onOpen} tabBarStyle={{ marginBottom: 0 }}
        items={group.pages.map((item) => ({ key: item.route, label: item.title }))} />
    </div>
  );
}
