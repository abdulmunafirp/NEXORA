import { Alert, Button, Drawer, Form, Input, InputNumber, Select, Space, Switch } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { ApprovalLimits, JOURNAL_TRANSACTION_TYPE, RULE_TRANSACTION_TYPES, type ApprovalRule, type ApprovalRuleRequest, type ApproverRole } from '../../models/approvalModels';
import type { JournalBranch } from '../../models/journalModels';
import { approvalService } from '../../services/approvalService';
import { RuleLevelEditor } from './RuleLevelEditor';

interface RuleDrawerProps {
  /** The rule to edit; null for a new rule. */
  readonly rule: ApprovalRule | null;
  readonly roles: readonly ApproverRole[];
  readonly branches: readonly JournalBranch[];
  readonly canConfigure: boolean;
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

interface RuleFormValues {
  readonly transactionType: string;
  readonly name: string;
  readonly organizationUnitId: string | null;
  readonly amountFrom: number;
  readonly amountTo: number | null;
  readonly requireIndependentApprover: boolean;
  readonly priority: number;
  readonly levels: readonly { approverRoleId: string }[];
}

function initialValues(rule: ApprovalRule | null): RuleFormValues {
  if (!rule) return { transactionType: JOURNAL_TRANSACTION_TYPE, name: '', organizationUnitId: null, amountFrom: 0, amountTo: null, requireIndependentApprover: true, priority: 100, levels: [{ approverRoleId: '' }] };
  return { ...rule, levels: rule.levels.map((l) => ({ approverRoleId: l.approverRoleId })) };
}

function toRequest(values: RuleFormValues): ApprovalRuleRequest {
  return {
    transactionType: values.transactionType,
    name: values.name.trim(),
    organizationUnitId: values.organizationUnitId ?? null,
    amountFrom: values.amountFrom ?? 0,
    amountTo: values.amountTo ?? null,
    requireIndependentApprover: values.requireIndependentApprover,
    priority: values.priority,
    levels: values.levels.map((l, i) => ({ level: i + 1, approverRoleId: l.approverRoleId })),
  };
}

/** Name, organization unit, amount range, priority, independence and the levels of a rule (ApprovalWorkflow.md §1.2). */
function RuleFields({ rule, roles, branches }: Pick<RuleDrawerProps, 'rule' | 'roles' | 'branches'>) {
  const unitOptions = branches.filter((b) => !b.isCompany).map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }));
  return (
    <>
      <Form.Item name="transactionType" label="Applies to" rules={[{ required: true }]} extra="Journals and each voucher type have their own rules.">
        <Select options={[...RULE_TRANSACTION_TYPES]} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={ApprovalLimits.name} /></Form.Item>
      <Form.Item name="organizationUnitId" label="Organization Name" extra="Empty = whole company. A rule for an organization unit (zone, branch …) applies to it and the units below it, and wins over company-wide rules.">
        <Select allowClear showSearch optionFilterProp="label" placeholder="Whole company – type to search" options={unitOptions} notFoundContent="No matching organization" />
      </Form.Item>
      <Space wrap>
        <Form.Item name="amountFrom" label="Amount from (inclusive)" rules={[{ required: true }]}><InputNumber min={0} className="w-48" /></Form.Item>
        <Form.Item name="amountTo" label="Amount below (empty = no limit)"><InputNumber min={0} className="w-48" /></Form.Item>
        <Form.Item name="priority" label="Priority" extra="Lower first when rules tie." rules={[{ required: true }]}><InputNumber min={0} className="w-32" /></Form.Item>
      </Space>
      <Form.Item name="requireIndependentApprover" label="Independent approval" valuePropName="checked"
        extra="On: the submitter never approves their own journal and one user decides at most one level.">
        <Switch />
      </Form.Item>
      <Form.Item label="Approval levels" required><RuleLevelEditor roles={roles} saved={rule?.levels ?? []} /></Form.Item>
    </>
  );
}

/** Create or edit an approval rule; deactivate / reactivate an existing one. */
export function RuleDrawer({ rule, roles, branches, canConfigure, onClose, onSaved }: RuleDrawerProps) {
  const size = useDrawerSize(640);
  const [form] = Form.useForm<RuleFormValues>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(initialValues(rule)), [form, rule]);
  const save = (values: RuleFormValues) => void run(
    () => (rule ? approvalService.updateRule(rule.id, toRequest(values), rule.rowVersion) : approvalService.createRule(toRequest(values))),
    { success: 'Approval rule saved.', onError: (error) => applyFieldErrors(form, error) },
  ).then((saved) => saved && onSaved());
  const toggle = () => rule && void run(() => approvalService.setRuleActive(rule, !rule.active), { success: rule.active ? 'Rule deactivated.' : 'Rule reactivated.' }).then((r) => r && onSaved());
  const extra = canConfigure && (
    <Space>
      {rule && <Button danger={rule.active} onClick={toggle} disabled={busy}>{rule.active ? 'Deactivate' : 'Reactivate'}</Button>}
      <Button type="primary" onClick={() => form.submit()} loading={busy}>Save</Button>
    </Space>
  );
  return (
    <Drawer open title={rule ? `Approval rule · ${rule.name}` : 'New approval rule'} onClose={onClose} size={size} destroyOnHidden extra={extra}>
      {rule?.warnings.map((w) => <Alert key={w} type="warning" showIcon className="mb-3" message={w} />)}
      <Form form={form} layout="vertical" onFinish={save} disabled={busy || !canConfigure}>
        <RuleFields rule={rule} roles={roles} branches={branches} />
      </Form>
    </Drawer>
  );
}
