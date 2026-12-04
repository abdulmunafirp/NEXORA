import { useCallback, useMemo, useState } from 'react';
import type { DataColumn } from '@/shared/components/data-table';
import { useAction } from '@/shared/hooks/useAction';
import { DeactivateUserDialog } from '../components/DeactivateUserDialog';
import { USER_COLUMNS } from '../components/userColumns';
import { UserRowActions } from '../components/UserRowActions';
import type { UserListItem } from '../models/userModels';
import { userService } from '../services/userService';

/**
 * Row actions of the user list (next_step.md R1): the columns with an action column (never exported) and the
 * deactivation dialog. Both changes use the row's version; a stale row answers 409 and the list reloads.
 */
export function useUserRowActions(reload: () => Promise<void>) {
  const [deactivating, setDeactivating] = useState<UserListItem | null>(null);
  const { run } = useAction();
  const reactivate = useCallback((user: UserListItem) => {
    void run(() => userService.reactivate(user), { success: `${user.username} was reactivated.` }).then(() => reload());
  }, [run, reload]);
  const columns = useMemo<readonly DataColumn<UserListItem>[]>(() => [
    ...USER_COLUMNS,
    {
      key: 'actions', title: 'Actions', value: () => '', exportable: false, width: 90,
      render: (u) => <UserRowActions user={u} onDeactivate={setDeactivating} onReactivate={reactivate} />,
    },
  ], [reactivate]);
  const close = (changed: boolean) => {
    setDeactivating(null);
    void (changed ? reload() : Promise.resolve());
  };
  const dialog = deactivating && <DeactivateUserDialog user={deactivating} onClose={close} />;
  return { columns, dialog };
}
