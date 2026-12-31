import { ApartmentOutlined } from '@ant-design/icons';
import type { ReactNode } from 'react';
import { useMyProfile } from '@/domains/profile/hooks/useProfileData';
import { ThemeOptions } from '@/shared/theme/ThemeOptions';
import { useAuth } from '../hooks/authContext';
import { UserAvatar } from './UserAvatar';

/** Who is signed in and the business unit of the session; mounted (and the unit loaded) when the menu is first opened. */
function UserIdentity() {
  const { session } = useAuth();
  const { state } = useMyProfile();
  const name = session?.claims.displayName ?? '';
  const unit = state.data?.organizations.find((candidate) => candidate.organizationId === session?.claims.organizationId)?.name;
  return (
    <div className="relative flex items-center gap-3 overflow-hidden px-4 py-4 text-white" style={{ background: 'var(--identity-background)' }}>
      <span aria-hidden="true" className="absolute -right-8 -top-12 size-32 rounded-full bg-white/10" />
      <span aria-hidden="true" className="absolute -bottom-14 right-10 size-24 rounded-full bg-white/5" />
      <span className="relative flex shrink-0 rounded-full border-2 border-white/80 shadow-md"><UserAvatar size={48} /></span>
      <div className="relative flex min-w-0 flex-col gap-0.5">
        <span className="truncate text-base font-semibold leading-snug" title={name}>{name}</span>
        <span className="flex min-h-5 items-center gap-1.5 text-xs leading-5 text-white/90">
          {unit && <ApartmentOutlined aria-hidden="true" />}
          <span className="truncate" title={unit}>{unit}</span>
        </span>
      </div>
    </div>
  );
}

/** Popup of the user menu: coloured identity header and theme choice above the entries, which scroll on low screens. The width leaves room for the rail on phones. */
export function UserMenuPanel({ menu }: { readonly menu: ReactNode }) {
  return (
    <div className="user-menu w-72 max-w-[calc(100vw-100px)] overflow-hidden rounded-lg border border-line bg-white shadow-xl">
      <UserIdentity />
      <ThemeOptions />
      {menu}
    </div>
  );
}
