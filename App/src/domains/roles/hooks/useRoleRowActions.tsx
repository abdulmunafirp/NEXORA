import { useCallback, useMemo, useState } from 'react';
import type { DataColumn, ExpandedRowConfig } from '@/shared/components/data-table';
import { useAction } from '@/shared/hooks/useAction';
import { roleColumnsWith } from '../components/roleColumns';
import { RolePermissionsPanel } from '../components/RolePermissionsPanel';
import { RoleRowActions } from '../components/RoleRowActions';
import type { RoleSummary } from '../models/roleModels';
import { roleService } from '../services/roleService';

const renderPermissions = (role: RoleSummary) => <RolePermissionsPanel role={role} />;

/** Which rows show their permissions; the Permissions button opens and closes a row (several may be open). */
function useExpandedRoles() {
  const [openIds, setOpenIds] = useState<readonly string[]>([]);
  const toggle = useCallback((role: RoleSummary) => {
    setOpenIds((ids) => (ids.includes(role.id) ? ids.filter((id) => id !== role.id) : [...ids, role.id]));
  }, []);
  const expandedRow = useMemo<ExpandedRowConfig<RoleSummary>>(() => ({ keys: openIds, render: renderPermissions }), [openIds]);
  return { openIds, toggle, expandedRow };
}

/**
 * Row actions of the role list (next_step.md R1): the columns with an action column (never exported) and the expanded
 * rows that list a role's permissions. A status change uses the row's version; a stale row answers 409 and the list reloads.
 */
export function useRoleRowActions(reload: () => Promise<void>) {
  const { run } = useAction();
  const { openIds, toggle, expandedRow } = useExpandedRoles();
  const changeStatus = useCallback((role: RoleSummary, action: 'deactivate' | 'reactivate') => {
    const success = action === 'deactivate' ? `${role.name} deactivated; it no longer grants permissions.` : `${role.name} reactivated.`;
    void run(() => roleService.setStatus(role, action), { success }).then(() => reload());
  }, [run, reload]);
  const columns: readonly DataColumn<RoleSummary>[] = useMemo(() => roleColumnsWith((r) => (
    <RoleRowActions role={r} onChangeStatus={changeStatus} permissionsOpen={openIds.includes(r.id)} onTogglePermissions={toggle} />
  )), [changeStatus, openIds, toggle]);
  return { columns, expandedRow };
}
