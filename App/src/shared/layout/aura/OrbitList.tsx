import { useState } from 'react';
import type { NavModule, NavPosition } from '../navigation/navigationModel';
import { orbitNumber, orbitTitle, singleGroup, TAGLINE } from './orbitMenuData';
import { OrbitIcon } from './OrbitIcon';
import { QuickLinkCards } from './OrbitQuickLinks';

interface OrbitListProps {
  readonly modules: readonly NavModule[];
  readonly position: NavPosition | undefined;
  readonly onChoose: (module: NavModule) => void;
  readonly onOpened: () => void;
}

/** Phones and tablets: the orbit as a scrolling list on a golden line; a module opens its menus below it. */
export function OrbitList({ modules, position, onChoose, onOpened }: OrbitListProps) {
  const [shown, setShown] = useState(position?.module.key);
  const choose = (module: NavModule) => {
    if (singleGroup(module)) onChoose(module);
    else setShown(shown === module.key ? undefined : module.key);
  };
  return (
    <div className="orbit-list">
      <ol className="m-0 flex list-none flex-col gap-3 p-0">
        {modules.map((module, index) => {
          const open = module.key === shown && !singleGroup(module);
          return (
            <li key={module.key} data-active={open || module.key === position?.module.key}>
              <button type="button" aria-expanded={singleGroup(module) ? undefined : open} data-initial-focus={index === 0 || undefined} onClick={() => choose(module)}>
                <OrbitIcon module={module} />
                <span><span aria-hidden="true" className="orbit-number">{orbitNumber(index)} </span>{orbitTitle(module)}</span>
              </button>
              {open && <div className="py-2 pl-[68px]"><QuickLinkCards module={module} activeGroup={position?.group.key} onOpened={onOpened} /></div>}
            </li>
          );
        })}
      </ol>
      <p className="m-0 pt-6 text-center text-xs opacity-75">{TAGLINE}</p>
    </div>
  );
}
