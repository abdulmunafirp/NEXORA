import { CheckCircleOutlined, EditOutlined, PlusOutlined, StopOutlined } from '@ant-design/icons';
import { Button, Card, Popconfirm } from 'antd';
import { useCallback, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { IconAction, RowActions } from '@/shared/components/IconAction';
import { useAction } from '@/shared/hooks/useAction';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import { useUnitTypesTable } from '../hooks/useUnitTypesTable';
import type { OrganizationUnitType } from '../models/organizationModels';
import { OrganizationPermissions } from '../models/organizationPermissions';
import { organizationService } from '../services/organizationService';
import { UnitTypeDrawer } from './UnitTypeDrawer';

interface UnitTypesTabProps {
  readonly types: readonly OrganizationUnitType[];
  readonly onChanged: () => void;
}

/**
 * Edit and deactivate/reactivate icon buttons of one type, with the action name as tooltip (next_step.md R1); needs
 * `admin.organization.configure`.
 */
function useTypeActions(onEdit: (type: OrganizationUnitType) => void, onChanged: () => void) {
  const { run } = useAction();
  const canConfigure = usePermissions().has(OrganizationPermissions.configure);
  const changeStatus = useCallback((t: OrganizationUnitType) => {
    const action = t.active ? 'deactivate' : 'reactivate';
    void run(() => organizationService.setTypeStatus(t.id, action, t.rowVersion), { success: `${t.name} ${action}d.` }).then(onChanged);
  }, [run, onChanged]);
  const actions = useCallback((t: OrganizationUnitType) => canConfigure && (
    <RowActions>
      <IconAction title="Edit" tone="edit" icon={<EditOutlined />} onClick={() => onEdit(t)} />
      <Popconfirm title={t.active ? 'Deactivate this type?' : 'Reactivate this type?'} onConfirm={() => changeStatus(t)}>
        <IconAction title={t.active ? 'Deactivate' : 'Reactivate'} tone={t.active ? 'danger' : 'success'}
          icon={t.active ? <StopOutlined /> : <CheckCircleOutlined />} />
      </Popconfirm>
    </RowActions>
  ), [canConfigure, onEdit, changeStatus]);
  return { actions, canConfigure };
}

/** Configurable hierarchy levels (OrganizationManagement.md §1.1). A type in use cannot be deactivated (409). */
export function UnitTypesTab({ types, onChanged }: UnitTypesTabProps) {
  const [editing, setEditing] = useState<OrganizationUnitType | null | undefined>(undefined);
  const { actions, canConfigure } = useTypeActions(setEditing, onChanged);
  const { columns, page, query, setQuery, reset, exporter } = useUnitTypesTable(types, actions);
  const newType = canConfigure && <Button icon={<PlusOutlined />} onClick={() => setEditing(null)}>New type</Button>;

  return (
    <Card title="Unit types" styles={insetCardHeaderStyles}>
      <DataTable<OrganizationUnitType> rowKey={(t) => t.id} columns={columns} page={page} loading={false} query={query} onQueryChange={setQuery}
        onReset={reset} exporter={exporter} toolbarExtra={newType} searchPlaceholder="Search code, name or parent" scrollX={860} />
      {editing !== undefined && <UnitTypeDrawer type={editing} types={types} onClose={() => setEditing(undefined)} onSaved={() => { setEditing(undefined); onChanged(); }} />}
    </Card>
  );
}
