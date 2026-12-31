import { Drawer } from 'antd';
import { SIDEBAR_WIDTH } from '@/shared/theme/theme';
import type { ShellNavigation } from './navigation/useNavigation';
import { Sidebar } from './sidebar/Sidebar';

interface MobileNavigationProps {
  readonly navigation: ShellNavigation;
  readonly open: boolean;
  readonly onClose: () => void;
  readonly onSearch: () => void;
}

/** Phone navigation: the sidebar slides in from the left over the page; the search takes its place. */
export function MobileNavigation({ navigation, open, onClose, onSearch }: MobileNavigationProps) {
  const search = () => { onClose(); onSearch(); };
  return (
    <Drawer open={open} onClose={onClose} placement="left" size={SIDEBAR_WIDTH.expanded} closable={false} title={null} destroyOnHidden
      styles={{ body: { padding: 0 } }} aria-label="Main navigation">
      <Sidebar navigation={navigation} collapsed={false} onOpened={onClose} onSearch={search} />
    </Drawer>
  );
}
