import { Form, Input, Modal, Select } from 'antd';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import {
  ORGANIZATION_CODE_PATTERN,
  OrganizationLimits,
  type CreateOrganizationRequest,
  type Currency,
  type OrganizationUnit,
  type OrganizationUnitType,
} from '../models/organizationModels';
import { organizationService } from '../services/organizationService';
import { OrganizationFields } from './OrganizationFields';

interface CreateUnitDialogProps {
  /** Parent unit; null creates the root unit. */
  readonly parent: OrganizationUnit | null;
  readonly types: readonly OrganizationUnitType[];
  readonly currencies: readonly Currency[];
  readonly onClose: () => void;
  readonly onCreated: (unit: OrganizationUnit) => void;
}

/** Types allowed under the parent (configured parent rules), or the root type when there is no parent. */
function allowedTypes(types: readonly OrganizationUnitType[], parent: OrganizationUnit | null) {
  return types.filter((t) => t.active && (parent ? t.allowedParentTypeIds.includes(parent.typeId) : t.isRoot));
}

/** Creates a unit under the selected parent (OrganizationManagement.md §1.2 step 1). */
export function CreateUnitDialog({ parent, types, currencies, onClose, onCreated }: CreateUnitDialogProps) {
  const [form] = Form.useForm<CreateOrganizationRequest>();
  const { run, busy } = useAction();
  const options = allowedTypes(types, parent);
  const typeId = Form.useWatch('typeId', form);
  const isFinancialEntity = options.find((t) => t.id === typeId)?.isFinancialEntity ?? false;
  const submit = (values: CreateOrganizationRequest) => void run(
    () => organizationService.create({ ...values, parentId: parent?.id ?? null, baseCurrencyCode: isFinancialEntity ? values.baseCurrencyCode ?? null : null }),
    { success: 'Organisation unit created.', onError: (error) => applyFieldErrors(form, error) },
  ).then((unit) => unit && onCreated(unit));

  return (
    <Modal open title={parent ? `Add unit under ${parent.code}` : 'Add root unit'} okText="Create" onOk={() => form.submit()} onCancel={onClose} confirmLoading={busy} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy} preserve={false}>
        <Form.Item name="typeId" label="Unit type" rules={[{ required: true, message: 'Choose the unit type.' }]} extra={options.length === 0 ? 'No unit type may be created under this unit.' : undefined}>
          <Select options={options.map((t) => ({ value: t.id, label: t.name }))} />
        </Form.Item>
        <Form.Item name="code" label="Code" rules={[{ required: true, message: 'Enter a code.' }, { pattern: ORGANIZATION_CODE_PATTERN, message: "Letters, digits, '-' and '_' only." }]} extra="Stored as typed; unique ignoring letter case and cannot be changed later.">
          <Input maxLength={OrganizationLimits.code} />
        </Form.Item>
        <OrganizationFields currencies={currencies} isFinancialEntity={isFinancialEntity} />
      </Form>
    </Modal>
  );
}
