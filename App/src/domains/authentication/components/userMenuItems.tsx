import { BellOutlined, IdcardOutlined, KeyOutlined, LogoutOutlined } from '@ant-design/icons';
import type { MenuProps } from 'antd';
import { brandColors, navigationAccents } from '@/shared/theme/theme';
import { UserMenuRow, type UserMenuRowProps } from './UserMenuRow';

type MenuItems = NonNullable<MenuProps['items']>;

const SIGN_OUT_ACCENT = { color: brandColors.error, tint: '#fdeceb' } as const;
const ROW_STYLE = { padding: '7px 10px', borderRadius: 6 } as const;

const row = (key: string, props: UserMenuRowProps): MenuItems[number] => ({ key, label: <UserMenuRow {...props} />, style: ROW_STYLE });

/** Entries of the user menu. */
export const USER_MENU_ITEMS: MenuItems = [
  row('profile', { icon: <IdcardOutlined />, title: 'My profile', hint: 'Your details and picture', accent: navigationAccents[0] }),
  row('notifications', { icon: <BellOutlined />, title: 'Notifications', hint: 'Messages and alerts', accent: navigationAccents[3] }),
  row('change-password', { icon: <KeyOutlined />, title: 'Change password', hint: 'Keep your account secure', accent: navigationAccents[1] }),
  { type: 'divider' },
  row('logout', { icon: <LogoutOutlined />, title: 'Sign out', hint: 'End this session', accent: SIGN_OUT_ACCENT }),
];
