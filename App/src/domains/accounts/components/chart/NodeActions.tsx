import { EditOutlined, FileAddOutlined, FolderAddOutlined } from '@ant-design/icons';
import { Button, Popconfirm, Space } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAction } from '@/shared/hooks/useAction';
import { AccountsPermissions } from '../../models/accountsPermissions';
import type { ChartTreeNode } from '../../models/chartModels';
import { chartService } from '../../services/chartService';
import type { ChartNodeDetails as Details } from '../../hooks/useChartData';
import type { ChartEditor } from './chartEditor';

interface NodeActionsProps {
  readonly node: ChartTreeNode;
  readonly details: Details | null;
  /** False for an inactive or non-financial organisation (read-only chart). */
  readonly canChange: boolean;
  readonly onEdit: (editor: ChartEditor) => void;
  readonly onChanged: () => void;
}

function useStatusChange(details: Details | null, onChanged: () => void) {
  const { run, busy } = useAction();
  const active = details?.kind === 'Group' ? details.group.active : details?.account.active;
  const action = active ? 'deactivate' : 'reactivate';
  const change = () => {
    if (!details) return;
    const work = (): Promise<unknown> => (details.kind === 'Group'
      ? chartService.setGroupStatus(details.group.id, action, details.group.rowVersion)
      : chartService.setAccountStatus(details.account.id, action, details.account.rowVersion));
    void run(work, { success: action === 'deactivate' ? 'Deactivated.' : 'Reactivated.' }).then(onChanged);
  };
  return { action, change, busy };
}

/** Add root group (type), add group / account (group), edit, deactivate / reactivate – each behind its permission. */
export function NodeActions({ node, details, canChange, onEdit, onChanged }: NodeActionsProps) {
  const { has } = usePermissions();
  const status = useStatusChange(details, onChanged);
  if (!canChange) return null;
  const group = details?.kind === 'Group' ? details.group : null;
  const canAdd = has(AccountsPermissions.coaCreate) && (node.kind === 'Type' || (group?.active ?? false));
  return (
    <Space wrap>
      {canAdd && <Button icon={<FolderAddOutlined />} onClick={() => onEdit({ kind: 'group', group: null, parent: group, typeCode: node.accountTypeCode })}>{group ? 'Add group' : 'Add root group'}</Button>}
      {canAdd && group && <Button icon={<FileAddOutlined />} onClick={() => onEdit({ kind: 'account', account: null, groupId: group.id, typeCode: group.accountTypeCode })}>Add account</Button>}
      {details && has(AccountsPermissions.coaEdit) && <Button icon={<EditOutlined />} onClick={() => onEdit(details.kind === 'Group'
        ? { kind: 'group', group: details.group, parent: null, typeCode: details.group.accountTypeCode }
        : { kind: 'account', account: details.account, groupId: details.account.groupId, typeCode: details.account.accountTypeCode })}>Edit</Button>}
      {details && has(AccountsPermissions.coaDeactivate) && (
        <Popconfirm title={status.action === 'deactivate' ? 'Deactivate? (groups need their active children deactivated first)' : 'Reactivate?'} onConfirm={status.change}>
          <Button danger={status.action === 'deactivate'} loading={status.busy}>{status.action === 'deactivate' ? 'Deactivate' : 'Reactivate'}</Button>
        </Popconfirm>
      )}
    </Space>
  );
}
