import { Layout, Skeleton } from 'antd';
import { Suspense, useState } from 'react';
import { Outlet, useLocation } from 'react-router';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { NotificationBell } from '@/domains/notifications/components/NotificationBell';
import { useShellTheme } from '@/shared/theme/themeContext';
import { AppHeader } from './AppHeader';
import { AuraOrbitMenu } from './aura/AuraOrbitMenu';
import { ModernHeader } from './aura/ModernHeader';
import { ORBIT_MENU_ID } from './aura/orbitMenuData';
import { useOrbitMenu } from './aura/useOrbitMenu';
import { CONTENT_SCROLL_ID } from './contentScroll';
import { MobileNavigation } from './MobileNavigation';
import { useNavigation, type ShellNavigation } from './navigation/useNavigation';
import { PageSearchDialog } from './search/PageSearchDialog';
import { useSearchShortcut } from './search/useSearchShortcut';
import { Sidebar } from './sidebar/Sidebar';
import { useViewport } from './useViewport';
import { WorkspaceTabs } from './WorkspaceNavigation';

const COPYRIGHT = `© ${new Date().getFullYear()} NEXORA. All rights reserved.`;

interface WithNavigation {
  readonly navigation: ShellNavigation;
}

/** Phone drawer state; the drawer closes as soon as the route changes. */
function useDrawerState() {
  const { pathname } = useLocation();
  const [openedAt, setOpenedAt] = useState<string | null>(null);
  return { open: openedAt === pathname, show: () => setOpenedAt(pathname), close: () => setOpenedAt(null) };
}

/** Copyright in the middle, notifications on the right (Modern theme: in the header). */
function WorkspaceFooter({ bell }: { readonly bell: boolean }) {
  return (
    <Layout.Footer className="grid grid-cols-[1fr_auto_1fr] items-center gap-2 border-t border-line text-xs text-ink-muted" style={{ flex: 'none', padding: '5px 16px' }}>
      <span className="col-start-2 text-center">{COPYRIGHT}</span>
      <span className="flex justify-end">{bell && <NotificationBell />}</span>
    </Layout.Footer>
  );
}

/** Tabs, routed page and footer; only the page area scrolls. Remounted per organisation so no stale data is kept. */
function Workspace({ navigation, bellInFooter }: WithNavigation & { readonly bellInFooter: boolean }) {
  const organizationId = useAuth().session?.claims.organizationId ?? '';
  const { position, open } = navigation;
  return (
    <Layout style={{ height: '100%', minWidth: 0 }}>
      {position && <WorkspaceTabs position={position} onOpen={(route) => open(route, position.module.key)} />}
      <div id={CONTENT_SCROLL_ID} style={{ flex: 1, minHeight: 0, overflowY: 'auto', display: 'flex', flexDirection: 'column' }}>
        <Layout.Content className="p-3 sm:p-4 md:px-6 md:py-4" style={{ flex: '1 0 auto' }}>
          <Suspense fallback={<Skeleton active paragraph={{ rows: 6 }} />}>
            <Outlet key={organizationId} />
          </Suspense>
        </Layout.Content>
      </div>
      <WorkspaceFooter bell={bellInFooter} />
    </Layout>
  );
}

/** Classic theme: sidebar; phones have a small header instead and the navigation in a drawer. */
function ClassicNavigation({ navigation, onSearch }: WithNavigation & { readonly onSearch: () => void }) {
  const { isMobile } = useViewport();
  const drawer = useDrawerState();
  const [collapsed, setCollapsed] = useState(false);
  if (!isMobile) {
    return <Sidebar navigation={navigation} collapsed={collapsed} onSearch={onSearch} onToggle={() => setCollapsed(!collapsed)} />;
  }
  return (
    <>
      <AppHeader onOpenNavigation={drawer.show} />
      <MobileNavigation navigation={navigation} open={drawer.open} onClose={drawer.close} onSearch={onSearch} />
    </>
  );
}

/**
 * Application shell (docs/UI/requirement.md): the navigation of the chosen theme – sidebar (Classic) or header with the
 * Aura Orbit overlay (Modern) – and the workspace with the pages of the current group as tabs. The workspace keeps its
 * place when the theme changes, so nothing entered is lost. Adapts live when the window is resized or the device
 * rotated. Inline styles: antd's unlayered `.ant-layout` rules beat layered utilities. `app-shell` pins the shell to
 * the dynamic viewport height.
 */
export function AppLayout() {
  const modern = useShellTheme() === 'modern';
  const { isMobile } = useViewport();
  const navigation = useNavigation();
  const search = useSearchShortcut();
  const orbit = useOrbitMenu(modern);
  const searchFromMenu = () => { orbit.close(); search.show(); };
  return (
    <Layout className="app-shell" style={{ overflow: 'hidden' }}>
      <div className={`flex min-h-0 flex-1 ${modern || isMobile ? 'flex-col' : ''}`}>
        {modern
          ? <ModernHeader navigation={navigation} menuId={ORBIT_MENU_ID} menuOpen={orbit.open} onToggleMenu={orbit.toggle} onSearch={searchFromMenu} />
          : <ClassicNavigation navigation={navigation} onSearch={search.show} />}
        <div className="flex min-h-0 min-w-0 flex-1" inert={orbit.open}><Workspace navigation={navigation} bellInFooter={!modern} /></div>
      </div>
      {orbit.open && <AuraOrbitMenu navigation={navigation} onClose={orbit.close} />}
      <PageSearchDialog navigation={navigation} open={search.open} onClose={search.close} />
    </Layout>
  );
}
