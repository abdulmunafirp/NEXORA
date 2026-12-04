import { PlusOutlined } from '@ant-design/icons';
import { Button, Descriptions, Empty, Form, Popconfirm, Skeleton, Space } from 'antd';
import { ActiveTag } from '@/shared/components/ActiveTag';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { saveErrorHandler } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useOrganizationUnit } from '../hooks/useOrganizationData';
import type { Currency, OrganizationDetails, OrganizationUnit } from '../models/organizationModels';
import { OrganizationPermissions } from '../models/organizationPermissions';
import { organizationService } from '../services/organizationService';
import { OrganizationFields } from './OrganizationFields';

interface OrganizationDetailPanelProps {
  readonly unitId: string | null;
  readonly currencies: readonly Currency[];
  readonly onChanged: () => void;
  readonly onAddChild: (parent: OrganizationUnit) => void;
}

/** Details of the selected unit: edit form, status actions and "add child unit". */
export function OrganizationDetailPanel({ unitId, currencies, onChanged, onAddChild }: OrganizationDetailPanelProps) {
  const { state, reload } = useOrganizationUnit(unitId);
  if (!unitId) {
    return <Empty description="Select a unit in the tree." />;
  }
  if (state.phase === 'failed') {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  if (!state.data) {
    return <Skeleton active />;
  }
  const refresh = () => {
    void reload();
    onChanged();
  };
  return <UnitEditor unit={state.data} currencies={currencies} onChanged={refresh} onAddChild={onAddChild} />;
}

interface UnitEditorProps {
  readonly unit: OrganizationUnit;
  readonly currencies: readonly Currency[];
  readonly onChanged: () => void;
  readonly onAddChild: (parent: OrganizationUnit) => void;
}

function UnitEditor({ unit, currencies, onChanged, onAddChild }: UnitEditorProps) {
  const [form] = Form.useForm<OrganizationDetails>();
  const { run, busy } = useAction();
  const canEdit = usePermissions().has(OrganizationPermissions.edit);
  useEffect(() => form.setFieldsValue(unit), [form, unit]);
  const save = (values: OrganizationDetails) => void run(() => organizationService.update(unit.id, values, unit.rowVersion), {
    success: 'Organisation unit saved.',
    onError: saveErrorHandler(form, onChanged),
  }).then((saved) => saved && onChanged());

  return (
    <div className="flex flex-col gap-4">
      <UnitSummary unit={unit} onAddChild={onAddChild} onChanged={onChanged} />
      <Form form={form} layout="vertical" onFinish={save} disabled={busy || !canEdit}>
        <OrganizationFields currencies={currencies} isFinancialEntity={unit.isFinancialEntity} currencyLocked={unit.currencyLocked} />
        {canEdit && <Button type="primary" htmlType="submit" loading={busy}>Save changes</Button>}
      </Form>
    </div>
  );
}

function UnitSummary({ unit, onAddChild, onChanged }: Omit<UnitEditorProps, 'currencies'>) {
  const { run, busy } = useAction();
  const { has } = usePermissions();
  const action = unit.active ? 'deactivate' : 'reactivate';
  const changeStatus = () => void run(() => organizationService.setStatus(unit.id, action, unit.rowVersion), {
    success: action === 'deactivate' ? 'Unit deactivated.' : 'Unit reactivated.',
  }).then(() => onChanged());

  return (
    <Descriptions size="small" column={{ xs: 1, md: 2 }} bordered extra={
      <Space wrap>
        {has(OrganizationPermissions.create) && <Button icon={<PlusOutlined />} onClick={() => onAddChild(unit)} disabled={!unit.active}>Add child unit</Button>}
        {has(OrganizationPermissions.deactivate) && (
          <Popconfirm title={action === 'deactivate' ? 'Deactivate this unit?' : 'Reactivate this unit?'} onConfirm={changeStatus}>
            <Button danger={action === 'deactivate'} loading={busy}>{action === 'deactivate' ? 'Deactivate' : 'Reactivate'}</Button>
          </Popconfirm>
        )}
      </Space>}>
      <Descriptions.Item label="Code">{unit.code}</Descriptions.Item>
      <Descriptions.Item label="Type">{unit.typeName}</Descriptions.Item>
      <Descriptions.Item label="Status"><ActiveTag active={unit.active} /></Descriptions.Item>
      <Descriptions.Item label="Financial entity">{unit.isFinancialEntity ? 'Yes' : 'No'}</Descriptions.Item>
    </Descriptions>
  );
}
