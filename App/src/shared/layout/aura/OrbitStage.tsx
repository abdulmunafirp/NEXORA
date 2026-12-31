import { useRef } from 'react';
import type { NavModule, NavPosition } from '../navigation/navigationModel';
import { OrbitHub } from './OrbitHub';
import { singleGroup } from './orbitMenuData';
import { OrbitNode } from './OrbitNode';
import { OrbitQuickLinks } from './OrbitQuickLinks';
import { OrbitRings } from './OrbitRings';
import { useActiveModule } from './useActiveModule';

interface OrbitStageProps {
  readonly modules: readonly NavModule[];
  readonly position: NavPosition | undefined;
  readonly onOpenModule: (module: NavModule) => void;
  readonly onOpened: () => void;
}

/** Desktop: the orbit with the modules and, on the right, the menus of the highlighted one. */
export function OrbitStage({ modules, position, onOpenModule, onOpened }: OrbitStageProps) {
  const panel = useRef<HTMLDivElement>(null);
  const { active, activate, hover, cancel } = useActiveModule(position?.module.key);
  const activeIndex = Math.max(modules.findIndex((module) => module.key === active), 0);
  const shown = modules[activeIndex];
  if (!shown) return null;
  const choose = (module: NavModule) => {
    activate(module.key);
    if (singleGroup(module)) onOpenModule(module);
    else window.requestAnimationFrame(() => panel.current?.querySelector('a')?.focus());
  };
  return (
    <div className="orbit-layout">
      <div className="orbit-stage">
        <OrbitRings count={modules.length} activeIndex={activeIndex} />
        <OrbitHub module={shown} />
        <ol className="m-0 list-none p-0">
          {modules.map((module, index) => (
            <OrbitNode key={module.key} module={module} index={index} count={modules.length} active={index === activeIndex}
              current={module.key === position?.module.key} onHover={hover} onLeave={cancel} onFocus={activate} onChoose={choose} />
          ))}
        </ol>
      </div>
      <div ref={panel} className="flex max-h-full min-h-0"><OrbitQuickLinks module={shown} activeGroup={position?.group.key} onOpened={onOpened} /></div>
    </div>
  );
}
