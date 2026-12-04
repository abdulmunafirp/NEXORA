import { Grid } from 'antd';

/**
 * Device class from Ant Design's breakpoints (theme tokens): phone below `md` (768px), tablet from `md` to `lg`
 * (992px), desktop from `lg`. Updates live when the window is resized or a device is rotated. The values are known on
 * the first render (antd reads them synchronously), so layouts do not flash the wrong variant.
 */
export function useViewport() {
  const screens = Grid.useBreakpoint();
  const isMobile = screens.md === false;
  const isTablet = !isMobile && screens.lg === false;
  return { isMobile, isTablet, isDesktop: !isMobile && !isTablet };
}

/** Drawer size: the given width on tablets and desktops, the full screen width on phones. */
export function useDrawerSize(width: number): number | string {
  return useViewport().isMobile ? '100%' : width;
}
