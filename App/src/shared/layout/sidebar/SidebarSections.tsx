import { DownOutlined } from '@ant-design/icons';
import type { NavModule, NavPosition } from '../navigation/navigationModel';
import { SidebarItem } from './SidebarItem';
import { useOpenSections } from './useOpenSections';

interface SectionProps {
  readonly module: NavModule;
  readonly activeGroup: string | undefined;
  /** The entry above is a single group too: no space between them. */
  readonly afterSingle: boolean;
  readonly open: boolean;
  readonly onToggle: () => void;
  readonly onOpened?: (() => void) | undefined;
}

/** A module: small label that closes and opens the section, then its groups. A single group stands on its own, without the label. */
function Section({ module, activeGroup, afterSingle, open, onToggle, onOpened }: SectionProps) {
  const items = module.groups.map((group) => (
    <SidebarItem key={group.key} group={group} moduleKey={module.key} active={group.key === activeGroup} onOpened={onOpened} />
  ));
  if (items.length === 1) return <div className={`flex flex-col ${afterSingle ? '' : 'mt-3'}`}>{items}</div>;
  return (
    <section aria-label={module.title} className="flex flex-col">
      <button type="button" aria-expanded={open} onClick={onToggle}
        className="group mx-2.5 mt-3 flex h-6 cursor-pointer items-center justify-between rounded-md px-2.5 text-[13.5px] font-medium text-rail-label focus-visible:outline-2 focus-visible:outline-brand-primary">
        <span className="opacity-60">{module.title}</span>
        <DownOutlined aria-hidden="true" className={`text-[9px] transition-opacity duration-150 group-hover:opacity-100 group-focus-visible:opacity-100 ${open ? 'opacity-0' : '-rotate-90'}`} />
      </button>
      {open && items}
    </section>
  );
}

interface SidebarSectionsProps {
  readonly modules: readonly NavModule[];
  readonly position: NavPosition | undefined;
  readonly onOpened?: (() => void) | undefined;
}

/** Expanded sidebar (docs/UI/reference/leftnavigator.png): every module with its groups. */
export function SidebarSections({ modules, position, onOpened }: SidebarSectionsProps) {
  const { isOpen, toggle } = useOpenSections(modules, position?.module.key);
  return modules.map((module, index) => (
    <Section key={module.key} module={module} activeGroup={module.key === position?.module.key ? position.group.key : undefined}
      afterSingle={modules[index - 1]?.groups.length === 1} open={isOpen(module.key)} onToggle={() => toggle(module.key)} onOpened={onOpened} />
  ));
}
