import { BellOutlined, IdcardOutlined, KeyOutlined, LogoutOutlined } from '@ant-design/icons';
import { Dropdown, type MenuProps } from 'antd';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useAvatarVersion } from '@/domains/profile/models/avatarVersion';
import { profileService } from '@/domains/profile/services/profileService';
import { AvatarImage } from '@/shared/components/AvatarImage';
import { useAuth } from '../hooks/authContext';
import { ChangePasswordDialog } from './ChangePasswordDialog';

const MENU_ITEMS: NonNullable<MenuProps['items']> = [
  { key: 'profile', icon: <IdcardOutlined />, label: 'My profile' },
  { key: 'notifications', icon: <BellOutlined />, label: 'Notifications' },
  { key: 'change-password', icon: <KeyOutlined />, label: 'Change password' },
  { type: 'divider' },
  { key: 'logout', icon: <LogoutOutlined />, label: 'Sign out' },
];

/** Header avatar diameter in px; the 64px header leaves room for it with comfortable vertical padding. */
const HEADER_AVATAR_SIZE = 40;

/** The signed-in user's picture (or initials); reloads after an upload or removal on the profile page. */
function HeaderAvatar({ userId, name }: { readonly userId: string; readonly name: string }) {
  const version = useAvatarVersion();
  return <AvatarImage size={HEADER_AVATAR_SIZE} name={name} reloadKey={`${userId}:${version}`} load={(signal) => profileService.avatar(signal)} />;
}

/** Header menu of the signed-in user: own profile, notifications, voluntary password change and sign-out. */
export function UserMenu() {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const [changingPassword, setChangingPassword] = useState(false);
  const onClick: MenuProps['onClick'] = ({ key }) => {
    if (key === 'logout') {
      void logout();
    } else if (key === 'profile' || key === 'notifications') {
      void navigate(`/${key}`);
    } else {
      setChangingPassword(true);
    }
  };

  return (
    <>
      <Dropdown menu={{ items: MENU_ITEMS, onClick }} trigger={['click']} placement="bottomRight">
        {/* Plain button: no hover background; the focus ring only appears for keyboard focus. */}
        <button type="button" aria-label="User menu"
          className="flex cursor-pointer items-center gap-2 rounded-md text-ink focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-brand-primary">
          <span className="hidden sm:inline">{session?.claims.displayName}</span>
          <HeaderAvatar userId={session?.claims.userId ?? ''} name={session?.claims.displayName ?? ''} />
        </button>
      </Dropdown>
      <ChangePasswordDialog open={changingPassword} onClose={() => setChangingPassword(false)} />
    </>
  );
}
