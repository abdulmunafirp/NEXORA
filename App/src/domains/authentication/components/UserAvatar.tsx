import { useAvatarVersion } from '@/domains/profile/models/avatarVersion';
import { profileService } from '@/domains/profile/services/profileService';
import { AvatarImage } from '@/shared/components/AvatarImage';
import { useAuth } from '../hooks/authContext';

/** The signed-in user's picture (or initials); reloads after an upload or removal on the profile page. */
export function UserAvatar({ size }: { readonly size: number }) {
  const { session } = useAuth();
  const version = useAvatarVersion();
  return <AvatarImage size={size} name={session?.claims.displayName ?? ''} reloadKey={`${session?.claims.userId ?? ''}:${version}`} load={(signal) => profileService.avatar(signal)} />;
}
