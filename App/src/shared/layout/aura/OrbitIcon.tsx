import { AppstoreOutlined } from '@ant-design/icons';
import { MENU_ICONS } from '../menuIcons';
import type { NavModule } from '../navigation/navigationModel';
import { motifOf } from './orbitMenuData';

/** Gold circle of a module: its drawing from the brand pattern, or its menu icon when there is none. */
export function OrbitIcon({ module }: { readonly module: NavModule }) {
  const motif = motifOf(module);
  return (
    <span aria-hidden="true" className="orbit-icon">
      {motif ? <svg><use href={motif} /></svg> : (module.icon && MENU_ICONS[module.icon]) || <AppstoreOutlined />}
    </span>
  );
}
