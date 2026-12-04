import { Drawer, Layout, Skeleton } from 'antd';
import { Suspense, useState } from 'react';
import { Outlet, useLocation } from 'react-router';
import { appConfig } from '@/config/env';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { sidebarGradient } from '@/shared/theme/theme';
import { AppHeader } from './AppHeader';
import { BrandMark } from './BrandMark';
import { CONTENT_SCROLL_ID } from './contentScroll';
import { SideNavigation } from './SideNavigation';
import { useViewport } from './useViewport';

const COPYRIGHT = `© ${new Date().getFullYear()} NEXORA. All rights reserved.`;
const SIDER_WIDTH = 240;
const MOBILE_NAV_WIDTH = 280;

/** Brand mark and menu; the menu scrolls on its own when it is taller than the screen. */
function NavigationPanel({ collapsed }: { readonly collapsed: boolean }) {
  return (
    <div className="flex h-full flex-col">
      <BrandMark name={appConfig.appName} collapsed={collapsed} />
      <nav aria-label="Main navigation" style={{ flex: 1, minHeight: 0, overflowY: 'auto', overflowX: 'hidden' }}>
        <SideNavigation />
      </nav>
    </div>
  );
}

/**
 * Navigation state per device: desktop and tablet collapse the side panel (tablets start collapsed via the Sider's
 * `lg` breakpoint); phones open the menu in a drawer, which closes as soon as the route changes.
 */
function useNavigationState(isMobile: boolean) {
  const [collapsed, setCollapsed] = useState(false);
  const [drawerOpen, setDrawerOpen] = useState(false);
  const { pathname } = useLocation();
  const [shownPath, setShownPath] = useState(pathname);
  if (pathname !== shownPath) { // a menu item was chosen: close the phone menu (adjust state during render)
    setShownPath(pathname);
    setDrawerOpen(false);
  }
  const toggle = () => (isMobile ? setDrawerOpen(true) : setCollapsed((value) => !value));
  return { collapsed, setCollapsed, drawerOpen: isMobile && drawerOpen, closeDrawer: () => setDrawerOpen(false), toggle };
}

/** Phone navigation: the same panel (gradient included) sliding in from the left over the page. */
function MobileNavigation({ open, onClose }: { readonly open: boolean; readonly onClose: () => void }) {
  return (
    <Drawer open={open} onClose={onClose} placement="left" size={MOBILE_NAV_WIDTH} closable={false} title={null}
      styles={{ body: { padding: 0, background: sidebarGradient } }} aria-label="Main navigation">
      <NavigationPanel collapsed={false} />
    </Drawer>
  );
}

/** Routed page and footer; only the page area scrolls. Remounted per organisation so no stale data is kept. */
function ShellContent() {
  const organizationId = useAuth().session?.claims.organizationId ?? '';
  return (
    <>
      <div id={CONTENT_SCROLL_ID} style={{ flex: 1, minHeight: 0, overflowY: 'auto', display: 'flex', flexDirection: 'column' }}>
        <Layout.Content className="p-3 sm:p-4 md:p-6" style={{ flex: '1 0 auto' }}>
          <Suspense fallback={<Skeleton active paragraph={{ rows: 6 }} />}>
            <Outlet key={organizationId} />
          </Suspense>
        </Layout.Content>
      </div>
      <Layout.Footer className="border-t border-line text-center text-xs text-ink-muted" style={{ flex: 'none', padding: '12px 16px' }}>
        {COPYRIGHT}
      </Layout.Footer>
    </>
  );
}

/**
 * Application shell, mobile first: fixed header and footer with the routed content in the only scrollable region.
 * Navigation is a drawer on phones, an icon-only side panel on tablets and a full side panel on desktops; it adapts
 * live when the window is resized or the device rotated. Inline styles: antd's unlayered `.ant-layout` rules beat
 * layered utilities. `app-shell` pins the shell to the dynamic viewport height (mobile browser bars included).
 */
export function AppLayout() {
  const { isMobile } = useViewport();
  const nav = useNavigationState(isMobile);
  return (
    <Layout className="app-shell" style={{ overflow: 'hidden' }}>
      {!isMobile && (
        <Layout.Sider collapsible trigger={null} collapsed={nav.collapsed} breakpoint="lg" onBreakpoint={nav.setCollapsed}
          width={SIDER_WIDTH} style={{ height: '100%' }}>
          <NavigationPanel collapsed={nav.collapsed} />
        </Layout.Sider>
      )}
      {isMobile && <MobileNavigation open={nav.drawerOpen} onClose={nav.closeDrawer} />}
      <Layout style={{ height: '100%', minWidth: 0 }}>
        <AppHeader mobile={isMobile} collapsed={nav.collapsed} onToggleNavigation={nav.toggle} />
        <ShellContent />
      </Layout>
    </Layout>
  );
}
