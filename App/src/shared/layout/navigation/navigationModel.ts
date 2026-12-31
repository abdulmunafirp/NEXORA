import type { MenuNode } from '@/domains/authentication/models/permissionModels';
import { DASHBOARD_GROUPS, DASHBOARD_ROUTE, MENU_GROUPS, MODULE_LABELS, type MenuGroupDefinition } from './menuGroups';

/** An existing page as the navigation shows it. */
export interface NavPage {
  readonly route: string;
  readonly title: string;
  /** True for a page listed a second time outside the module that owns it (dashboard shortcuts). */
  readonly shortcut?: boolean;
}

/** An entry of a module in the sidebar; its pages are the workspace tabs. */
export interface NavGroup {
  readonly key: string;
  readonly title: string;
  readonly icon: string | null;
  readonly pages: readonly NavPage[];
}

/** A section of the sidebar. */
export interface NavModule {
  readonly key: string;
  readonly title: string;
  readonly icon: string | null;
  readonly groups: readonly NavGroup[];
}

/** Where the current page sits in the navigation. */
export interface NavPosition {
  readonly module: NavModule;
  readonly group: NavGroup;
  readonly page: NavPage;
}

type IsImplemented = (route: string) => boolean;

function pagesOf(nodes: readonly MenuNode[], isImplemented: IsImplemented): NavPage[] {
  return nodes.flatMap((node) => {
    if (!node.route) return pagesOf(node.children, isImplemented);
    return isImplemented(node.route) ? [{ route: node.route, title: node.title }] : [];
  });
}

function toGroup(moduleKey: string, definition: MenuGroupDefinition, pages: readonly NavPage[]): NavGroup {
  return { key: `${moduleKey}:${definition.title}`, title: definition.title, icon: definition.icon, pages };
}

/** Pages directly below a module, arranged by {@link MENU_GROUPS}; unlisted pages follow under the module's own name. */
function groupLeafPages(node: MenuNode, pages: readonly NavPage[]): NavGroup[] {
  const listed = MENU_GROUPS.map((definition) => toGroup(node.code, definition, pages.filter((page) => definition.routes.includes(page.route))));
  const unlisted = pages.filter((page) => !MENU_GROUPS.some((definition) => definition.routes.includes(page.route)));
  return [...listed, { key: `${node.code}:other`, title: node.title, icon: node.icon, pages: unlisted }];
}

/** Dashboard groups: definition order, titles from the user's menu, everything but the dashboard marked as a shortcut. */
function dashboardGroups(node: MenuNode, allPages: readonly NavPage[]): NavGroup[] {
  return DASHBOARD_GROUPS.map((definition) => toGroup(node.code, definition, definition.routes.flatMap((route) => {
    const page = allPages.find((candidate) => candidate.route === route);
    return page ? [route === DASHBOARD_ROUTE ? page : { ...page, shortcut: true }] : [];
  })));
}

function groupsOf(node: MenuNode, allPages: readonly NavPage[], isImplemented: IsImplemented): NavGroup[] {
  if (node.route === DASHBOARD_ROUTE) return dashboardGroups(node, allPages);
  if (node.route) return groupLeafPages(node, pagesOf([node], isImplemented));
  // Groups an administrator created in the menu configuration are kept as they are.
  const nested = node.children.filter((child) => !child.route)
    .map((child) => ({ key: `${node.code}:${child.code}`, title: child.title, icon: child.icon, pages: pagesOf(child.children, isImplemented) }));
  return [...groupLeafPages(node, pagesOf(node.children.filter((child) => child.route), isImplemented)), ...nested];
}

/** A group with a single page needs no name of its own: it is shown under the page's name. The dashboard keeps its name. */
function withDirectName(group: NavGroup): NavGroup {
  const [only, ...others] = group.pages;
  if (!only || others.length > 0 || only.route === DASHBOARD_ROUTE) return group;
  return { ...group, title: only.title };
}

/** Name and icon of a module in the navigation. */
function moduleLabel({ code, title, icon }: MenuNode): Pick<NavModule, 'title' | 'icon'> {
  const label = MODULE_LABELS[code];
  if (!label) return { title, icon };
  const { standard, shown } = label;
  return { title: title === standard.title ? shown.title : title, icon: icon === standard.icon ? shown.icon : icon };
}

/**
 * Arranges the server menu (already filtered to the user's permissions) as modules → groups → pages. Pages this frontend
 * build does not implement are left out, and so are groups and modules that end up empty.
 */
export function buildModules(menu: readonly MenuNode[], isImplemented: IsImplemented): NavModule[] {
  const allPages = pagesOf(menu, isImplemented);
  return menu
    .map((node) => ({
      key: node.code, ...moduleLabel(node),
      groups: groupsOf(node, allPages, isImplemented).filter((group) => group.pages.length > 0).map(withDirectName),
    }))
    .filter((module) => module.groups.length > 0);
}

function positionIn(module: NavModule, route: string, includeShortcuts: boolean): NavPosition | undefined {
  for (const group of module.groups) {
    const page = group.pages.find((candidate) => candidate.route === route && (includeShortcuts || !candidate.shortcut));
    if (page) return { module, group, page };
  }
  return undefined;
}

/** Position of a route: in the preferred module when it lists the page, otherwise in the module that owns it. */
export function findPosition(modules: readonly NavModule[], route: string, preferredKey: string | null): NavPosition | undefined {
  const preferred = modules.find((module) => module.key === preferredKey);
  const inPreferred = preferred && positionIn(preferred, route, true);
  if (inPreferred) return inPreferred;
  for (const module of modules) {
    const position = positionIn(module, route, false);
    if (position) return position;
  }
  return undefined;
}

