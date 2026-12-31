import { SearchOutlined } from '@ant-design/icons';
import { Tooltip } from 'antd';

const SHORTCUT = /mac|iphone|ipad/i.test(navigator.userAgent) ? '⌘K' : 'Ctrl K';

/** Opens the page search; looks like a field and names its shortcut. */
export function SidebarSearch({ collapsed, onOpen }: { readonly collapsed: boolean; readonly onOpen: () => void }) {
  return (
    <Tooltip title={collapsed ? `Search (${SHORTCUT})` : ''} placement="right">
      <button type="button" aria-label="Search pages" aria-haspopup="dialog" onClick={onOpen}
        className={`mx-2.5 mt-3 flex h-[30px] shrink-0 cursor-pointer items-center gap-2 rounded-md border border-rail-line bg-white text-[13px] text-rail-ink shadow-xs transition-colors duration-200 hover:border-rail-label focus-visible:outline-2 focus-visible:outline-brand-primary ${collapsed ? 'justify-center' : 'pl-2.5 pr-2'}`}>
        <SearchOutlined className="text-[15px]" />
        {!collapsed && <span className="flex-1 text-left">Search</span>}
        {!collapsed && <kbd className="rounded border border-rail-line bg-rail px-1.5 font-sans text-[11px] leading-4 text-rail-label">{SHORTCUT}</kbd>}
      </button>
    </Tooltip>
  );
}
