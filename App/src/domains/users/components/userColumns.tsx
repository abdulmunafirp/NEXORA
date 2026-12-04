import { AvatarImage } from '@/shared/components/AvatarImage';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { formatDateTime, formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import type { UserListItem } from '../models/userModels';
import { userService } from '../services/userService';
import { IdentityStatusTag } from './UserStatusTags';

/**
 * Circular list avatar. It is taller than a 22px text line, so negative vertical margins let it reach into the cell's
 * padding instead: the row keeps the standard 40px height (theme `cellPaddingBlockMD`) with the avatar centred.
 */
const AVATAR_SIZE = 28;
const TEXT_LINE_HEIGHT = 22;
const AVATAR_OVERHANG = (AVATAR_SIZE - TEXT_LINE_HEIGHT) / 2;
const AVATAR_COLUMN_WIDTH = 72;
/** Hover preview of a picture: large enough to see the face, small enough to stay a popup beside the row. */
const AVATAR_PREVIEW_SIZE = 200;

const IDENTITY_LABELS: Readonly<Record<UserListItem['identityStatus'], string>> = { Provisioned: 'Login ready', Pending: 'Pending' };

/** Columns of the user list (screen and export); keys are the API's sort/search/filter names (UserListCriteria). */
export const USER_COLUMNS: readonly DataColumn<UserListItem>[] = [
  {
    // Screen only: not sortable, searchable or exported. Pictures load per row through the existing user avatar endpoint.
    key: 'avatar', title: 'Photo', value: () => null, width: AVATAR_COLUMN_WIDTH, exportable: false,
    render: (u) => (
      <span className="flex" style={{ marginBlock: -AVATAR_OVERHANG }}>
        <AvatarImage size={AVATAR_SIZE} previewSize={AVATAR_PREVIEW_SIZE} placeholder="icon" name={u.displayName} reloadKey={u.id} load={(signal) => userService.avatar(u.id, signal)} />
      </span>
    ),
  },
  { key: 'username', title: 'Username', value: (u) => u.username, sortable: true, searchable: true, width: 200 },
  { key: 'displayName', title: 'Name', value: (u) => u.displayName, sortable: true, searchable: true },
  { key: 'email', title: 'Email', value: (u) => u.email, sortable: true, searchable: true, responsive: ['md'] },
  activeColumn<UserListItem>(),
  {
    key: 'identityStatus', title: 'Identity', value: (u) => u.identityStatus, exportValue: (u) => IDENTITY_LABELS[u.identityStatus],
    sortable: true, width: 140, responsive: ['lg'],
    filterOptions: [{ label: 'Login ready', value: 'Provisioned' }, { label: 'Pending', value: 'Pending' }],
    render: (u) => <IdentityStatusTag status={u.identityStatus} />,
  },
  {
    key: 'lastLoginAt', title: 'Last login', value: (u) => u.lastLoginAt, sortable: true, width: 190, responsive: ['lg'],
    exportValue: (u) => formatDateTimeOrEmpty(u.lastLoginAt), render: (u) => formatDateTime(u.lastLoginAt),
  },
];
