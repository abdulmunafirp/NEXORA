import { Button, Drawer, Form, Input, InputNumber, Select, Switch } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { ORGANIZATION_CODE_PATTERN, OrganizationLimits, type CreateUnitTypeRequest, type OrganizationUnitType } from '../models/organizationModels';
import { organizationService } from '../services/organizationService';

interface UnitTypeDrawerProps {
  /** The type to edit, or null to create a new one. */
  readonly type: OrganizationUnitType | null;
  readonly types: readonly OrganizationUnitType[];
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

function saveType(type: OrganizationUnitType | null, values: CreateUnitTypeRequest) {
  const { code, ...request } = values;
  return type ? organizationService.updateType(type.id, request, type.rowVersion) : organizationService.createType({ ...request, code });
}

/** Code (fixed after creation), name, allowed parents, financial flag and display order. */
function UnitTypeFields({ type, types }: Pick<UnitTypeDrawerProps, 'type' | 'types'>) {
  const parentOptions = types.filter((t) => t.id !== type?.id).map((t) => ({ value: t.id, label: t.name }));
  return (
    <>
      <Form.Item name="code" label="Code" rules={[{ required: !type, message: 'Enter a code.' }, { pattern: ORGANIZATION_CODE_PATTERN, message: "Letters, digits, '-' and '_' only." }]}>
        <Input maxLength={OrganizationLimits.code} disabled={!!type} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }, { max: OrganizationLimits.name }]}>
        <Input maxLength={OrganizationLimits.name} />
      </Form.Item>
      <Form.Item name="allowedParentTypeIds" label="Allowed parent types" extra="Leave empty only for the root type (one per installation).">
        <Select mode="multiple" options={parentOptions} optionFilterProp="label" />
      </Form.Item>
      <Form.Item name="isFinancialEntity" label="Financial entity (own base currency and books)" valuePropName="checked">
        <Switch />
      </Form.Item>
      <Form.Item name="sortOrder" label="Display order" rules={[{ required: true }]}>
        <InputNumber min={0} max={10000} className="w-full" />
      </Form.Item>
    </>
  );
}

/** Create or edit a unit type (OrganizationManagement.md §1.1). */
export function UnitTypeDrawer({ type, types, onClose, onSaved }: UnitTypeDrawerProps) {
  const drawerSize = useDrawerSize(440);
  const [form] = Form.useForm<CreateUnitTypeRequest>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(type ?? { isFinancialEntity: false, sortOrder: 100, allowedParentTypeIds: [] }), [form, type]);
  const submit = (values: CreateUnitTypeRequest) => void run(() => saveType(type, values), {
    success: 'Unit type saved.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((saved) => saved && onSaved());

  return (
    <Drawer open title={type ? `Unit type ${type.code}` : 'New unit type'} onClose={onClose} size={drawerSize} destroyOnHidden
      extra={<Button type="primary" onClick={() => form.submit()} loading={busy}>Save</Button>}>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
        <UnitTypeFields type={type} types={types} />
      </Form>
    </Drawer>
  );
}
