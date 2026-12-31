import { useMemo, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { isImplementedRoute } from '@/app/router/routeConfig';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { buildModules, findPosition, type NavModule, type NavPosition } from './navigationModel';

/** History state of links inside the shell: the module they were opened from (a report opened from the dashboard stays there). */
export interface NavigationState {
  readonly module: string;
}

export interface ShellNavigation {
  readonly loading: boolean;
  readonly modules: readonly NavModule[];
  /** Undefined on pages outside the menu (profile, notifications, access denied, unknown addresses). */
  readonly position: NavPosition | undefined;
  readonly open: (route: string, moduleKey: string) => void;
}

function moduleFromState(state: unknown): string | null {
  const key = (state as Partial<NavigationState> | null)?.module;
  return typeof key === 'string' ? key : null;
}

/**
 * The module of the current page. Pages rewrite their own query string (filters) without the history state, so the
 * module is remembered for as long as the path stays the same.
 */
function usePreferredModule(): string | null {
  const { pathname, state } = useLocation();
  const fromState = moduleFromState(state);
  const [remembered, setRemembered] = useState({ pathname, key: fromState });
  const key = fromState ?? (remembered.pathname === pathname ? remembered.key : null);
  if (remembered.pathname !== pathname || remembered.key !== key) { // adjust state during render
    setRemembered({ pathname, key });
  }
  return key;
}

/** Modules, groups and the current position, from the user's effective menu; rebuilt after sign-in and organisation switch. */
export function useNavigation(): ShellNavigation {
  const { status, menu } = usePermissions();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const preferred = usePreferredModule();
  const modules = useMemo(() => buildModules(menu, isImplementedRoute), [menu]);
  return {
    loading: status === 'loading' && menu.length === 0,
    modules,
    position: findPosition(modules, pathname, preferred),
    open: (route, moduleKey) => void navigate(route, { state: { module: moduleKey } satisfies NavigationState }),
  };
}
