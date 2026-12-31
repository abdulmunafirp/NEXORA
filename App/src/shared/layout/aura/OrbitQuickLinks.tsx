import { AppstoreOutlined } from '@ant-design/icons';
import { Link } from 'react-router';
import { MENU_ICONS } from '../menuIcons';
import type { NavModule } from '../navigation/navigationModel';
import type { NavigationState } from '../navigation/useNavigation';
import { orbitTitle, TAGLINE } from './orbitMenuData';

interface QuickLinksProps {
  readonly module: NavModule;
  readonly activeGroup: string | undefined;
  readonly onOpened: () => void;
}

/** The menus of a module as cards; a card opens the first page of its menu, the others are the workspace tabs. */
export function QuickLinkCards({ module, activeGroup, onOpened }: QuickLinksProps) {
  return (
    <ul className="m-0 flex list-none flex-col gap-2.5 p-0">
      {module.groups.map((group) => (
        <li key={group.key}>
          <Link to={group.pages[0]?.route ?? '/'} state={{ module: module.key } satisfies NavigationState} onClick={onOpened}
            aria-current={group.key === activeGroup ? 'true' : undefined} className="orbit-card">
            <span aria-hidden="true" className="orbit-card-icon">{(group.icon && MENU_ICONS[group.icon]) || <AppstoreOutlined />}</span>
            <span className="flex min-w-0 flex-col gap-0.5">
              <span className="text-[13.5px] font-semibold leading-snug">{group.title}</span>
              <span className="line-clamp-2 text-xs leading-snug opacity-75">{group.pages.map((page) => page.title).join(', ')}</span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  );
}

/** Glass card on the right: quick links of the highlighted module. */
export function OrbitQuickLinks(props: QuickLinksProps) {
  return (
    <section aria-label={`${orbitTitle(props.module)} menus`} className="orbit-panel">
      <h2 className="orbit-panel-title">Explore {orbitTitle(props.module)} <span aria-hidden="true">•</span> Quick links</h2>
      <div className="min-h-0 flex-1 overflow-y-auto p-0.5"><QuickLinkCards {...props} /></div>
      <p className="m-0 pt-3 text-xs opacity-75">{TAGLINE}</p>
    </section>
  );
}
