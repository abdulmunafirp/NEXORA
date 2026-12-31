import { Dropdown, Tooltip } from 'antd';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useMyProfile } from '@/domains/profile/hooks/useProfileData';
import { useAuth } from '../hooks/authContext';
import { ChangePasswordDialog } from './ChangePasswordDialog';
import { UserAvatar } from './UserAvatar';
import { USER_MENU_ITEMS } from './userMenuItems';
import { UserMenuPanel } from './UserMenuPanel';

const BUTTON = 'flex w-full shrink-0 cursor-pointer items-center gap-2 py-2.5 transition-colors duration-200 hover:bg-rail-hover focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-brand-primary';

/** The popup opens to the right of the sidebar, its lower edge just above the bottom of the window; it moves in when there is no room. */
const BESIDE_SIDEBAR = { points: ['bl', 'br'], offset: [8, -8], overflow: { shiftX: true, shiftY: true } };

/** Avatar diameter in px in the sidebar. */
const AVATAR_SIZE = 28;

/** Name and email beside the picture in the expanded sidebar. */
function UserNames({ name }: { readonly name: string }) {
  const email = useMyProfile().state.data?.email;
  return (
    <span className="flex min-w-0 flex-col">
      <span className="truncate text-[13px] font-semibold leading-[18px] text-ink">{name}</span>
      {email && <span className="truncate text-xs leading-4 text-rail-label">{email}</span>}
    </span>
  );
}

interface UserMenuProps {
  /** Collapsed sidebar: the picture is centred. */
  readonly compact: boolean;
  /** Where the popup opens: beside the sidebar, above the picture in the phone drawer, or below it in the Modern header. */
  readonly popup: 'beside' | 'above' | 'below';
}

/**
 * The signed-in user at the bottom of the sidebar (collapsed: the picture, name on hover). The popup shows the name and
 * business unit and opens the own profile, notifications, voluntary password change and sign-out.
 */
export function UserMenu({ compact, popup }: UserMenuProps) {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const name = session?.claims.displayName ?? '';
  const [changingPassword, setChangingPassword] = useState(false);
  const [open, setOpen] = useState(false);
  const actions: Readonly<Record<string, () => void>> = {
    profile: () => void navigate('/profile'),
    notifications: () => void navigate('/notifications'),
    'change-password': () => setChangingPassword(true),
    logout: () => void logout(),
  };
  const menu = { items: USER_MENU_ITEMS, onClick: ({ key }: { key: string }) => actions[key]?.() };

  return (
    <>
      <Dropdown open={open} onOpenChange={setOpen} menu={menu} trigger={['click']} placement={popup === 'below' ? 'bottomRight' : 'topLeft'} {...(popup === 'beside' ? { align: BESIDE_SIDEBAR } : {})} popupRender={(node) => <UserMenuPanel menu={node} />}>
        <Tooltip title={open || !compact ? '' : name} placement={popup === 'below' ? 'bottomRight' : 'right'}>
          <button type="button" aria-label="User menu" className={`${BUTTON} ${compact ? 'justify-center' : 'px-4 text-left'}`}>
            <UserAvatar size={AVATAR_SIZE} />
            {!compact && <UserNames name={name} />}
          </button>
        </Tooltip>
      </Dropdown>
      <ChangePasswordDialog open={changingPassword} onClose={() => setChangingPassword(false)} />
    </>
  );
}
