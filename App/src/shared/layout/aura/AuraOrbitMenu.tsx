import { useEffect, useRef, type MouseEvent } from 'react';
import type { NavModule } from '../navigation/navigationModel';
import type { ShellNavigation } from '../navigation/useNavigation';
import { useViewport } from '../useViewport';
import { OrbitList } from './OrbitList';
import { ORBIT_MENU_ID } from './orbitMenuData';
import { OrbitStage } from './OrbitStage';

interface AuraOrbitMenuProps {
  readonly navigation: ShellNavigation;
  readonly onClose: () => void;
}

/** Moves the keyboard into the menu when it opens and back to where it was when it closes. */
function useMenuFocus() {
  const ref = useRef<HTMLElement>(null);
  useEffect(() => {
    const before = document.activeElement;
    ref.current?.querySelector<HTMLElement>('[data-initial-focus]')?.focus({ preventScroll: true });
    return () => { if (before instanceof HTMLElement && before.isConnected) before.focus({ preventScroll: true }); };
  }, []);
  return ref;
}

/**
 * Aura Orbit Navigation (docs/UI/reference/sample.jpg): the navigation of the Modern theme as an overlay below the
 * header. The modules and menus come from the user's own menu. Sizes, images and texts: orbitMenuData.ts.
 */
export function AuraOrbitMenu({ navigation, onClose }: AuraOrbitMenuProps) {
  const { modules, position, open } = navigation;
  const { isDesktop } = useViewport();
  const ref = useMenuFocus();
  const openModule = (module: NavModule) => {
    const page = module.groups[0]?.pages[0];
    if (page) open(page.route, module.key);
    onClose();
  };
  const closeOutside = (event: MouseEvent) => {
    if (event.target instanceof Element && !event.target.closest('button, a, section')) onClose();
  };
  return (
    <nav ref={ref} id={ORBIT_MENU_ID} aria-label="Main navigation" className="orbit-overlay" onClick={closeOutside}>
      {isDesktop
        ? <OrbitStage modules={modules} position={position} onOpenModule={openModule} onOpened={onClose} />
        : <OrbitList modules={modules} position={position} onChoose={openModule} onOpened={onClose} />}
    </nav>
  );
}
