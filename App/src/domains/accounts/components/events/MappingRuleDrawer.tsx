import { Button, Drawer, Form, Input, Popconfirm, Radio, Select, Space } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { EventMappingForm } from '../../hooks/useEventMappingData';
import { ITEM_CATEGORY_DIMENSION, MappingLimits, ROLE_LABEL, type EventDefinition, type MappingRule, type MappingRuleRequest, type MappingSide } from '../../models/eventModels';
import { eventService } from '../../services/eventService';

interface MappingRuleDrawerProps {
  readonly definition: EventDefinition;
  /** The rule to edit; null for a new rule. */
  readonly rule: MappingRule | null;
  readonly form: EventMappingForm;
  readonly canConfigure: boolean;
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

type Values = Omit<MappingRuleRequest, 'eventCode'>;

function initialValues(definition: EventDefinition, rule: MappingRule | null): Values {
  if (rule) return { ...rule };
  const first = definition.components[0];
  return { component: first?.code ?? '', side: first?.sides[0] ?? 'Dr', accountSource: 'Fixed', ledgerAccountId: null, accountRole: null, branchId: null, partyCategory: null, paymentMethod: null, itemCategory: null };
}

const clean = (value: string | null | undefined) => (value && value.trim() ? value.trim() : null);

/** Component and side of the event, a fixed account or a role, optional conditions (more conditions = more specific). */
function RuleFields({ definition, form }: { readonly definition: EventDefinition; readonly form: EventMappingForm }) {
  const component = Form.useWatch<string | undefined>('component');
  const source = Form.useWatch<string | undefined>('accountSource') ?? 'Fixed';
  const sides: readonly MappingSide[] = definition.components.find((c) => c.code === component)?.sides ?? ['Dr', 'Cr'];
  return (
    <>
      <Form.Item name="component" label="Component" rules={[{ required: true }]}><Select options={definition.components.map((c) => ({ value: c.code, label: `${c.name} (${c.code})` }))} /></Form.Item>
      <Form.Item name="side" label="Side" rules={[{ required: true }]}><Radio.Group options={sides.map((s) => ({ value: s, label: s === 'Dr' ? 'Debit' : 'Credit' }))} /></Form.Item>
      <Form.Item name="accountSource" label="Account" rules={[{ required: true }]}><Radio.Group options={[{ value: 'Fixed', label: 'Fixed ledger account' }, { value: 'Role', label: 'Role from the event' }]} /></Form.Item>
      {source === 'Fixed'
        ? <Form.Item name="ledgerAccountId" label="Ledger account" rules={[{ required: true, message: 'Choose the account.' }]}><Select showSearch optionFilterProp="label" options={form.accounts.map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }))} /></Form.Item>
        : <Form.Item name="accountRole" label="Role" rules={[{ required: true, message: 'Choose the role.' }]}><Select options={definition.accountRoles.map((r) => ({ value: r, label: ROLE_LABEL[r] ?? r }))} /></Form.Item>}
      <Form.Item name="branchId" label="Only for branch" extra={form.branches.length === 0 ? 'Branches are listed for users with accounts.journal.view.' : 'Empty = every branch.'}>
        <Select allowClear showSearch optionFilterProp="label" options={form.branches.map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }))} />
      </Form.Item>
      <Space wrap>
        <Form.Item name="partyCategory" label="Only for party category"><Input maxLength={MappingLimits.dimension} allowClear /></Form.Item>
        <Form.Item name="paymentMethod" label="Only for payment method"><Input maxLength={MappingLimits.dimension} allowClear /></Form.Item>
        {definition.dimensions.includes(ITEM_CATEGORY_DIMENSION) && (
          <Form.Item name="itemCategory" label="Only for item category" tooltip="Item category code of Inventory; the rule applies to the event's lines of that category.">
            <Input maxLength={MappingLimits.dimension} allowClear />
          </Form.Item>
        )}
      </Space>
    </>
  );
}

/** Create or edit a mapping rule; deactivate / reactivate an existing one. */
export function MappingRuleDrawer({ definition, rule, form, canConfigure, onClose, onSaved }: MappingRuleDrawerProps) {
  const size = useDrawerSize(600);
  const [antForm] = Form.useForm<Values>();
  const { run, busy } = useAction();
  useEffect(() => antForm.setFieldsValue(initialValues(definition, rule)), [antForm, definition, rule]);
  const save = (v: Values) => {
    const request: MappingRuleRequest = { ...v, eventCode: definition.code, ledgerAccountId: v.accountSource === 'Fixed' ? v.ledgerAccountId : null, accountRole: v.accountSource === 'Role' ? v.accountRole : null,
      branchId: v.branchId ?? null, partyCategory: clean(v.partyCategory), paymentMethod: clean(v.paymentMethod), itemCategory: clean(v.itemCategory) };
    void run(() => (rule ? eventService.update(rule.id, request, rule.rowVersion) : eventService.create(request)), { success: 'Mapping rule saved.', onError: (e) => applyFieldErrors(antForm, e) })
      .then((r) => r && onSaved());
  };
  const toggle = () => rule && void run(() => eventService.setStatus(rule, rule.active ? 'deactivate' : 'reactivate'), { success: 'Status changed.' }).then((r) => r && onSaved());
  const extra = canConfigure && (
    <Space>
      {rule && <Popconfirm title={rule.active ? 'Deactivate this rule?' : 'Reactivate this rule?'} onConfirm={toggle}><Button danger={rule.active} disabled={busy}>{rule.active ? 'Deactivate' : 'Reactivate'}</Button></Popconfirm>}
      <Button type="primary" onClick={() => antForm.submit()} loading={busy}>Save</Button>
    </Space>
  );
  return (
    <Drawer open title={rule ? `Rule · ${rule.component} ${rule.side}` : `New rule · ${definition.name}`} onClose={onClose} size={size} destroyOnHidden extra={extra}>
      <Form form={antForm} layout="vertical" onFinish={save} disabled={busy || !canConfigure}><RuleFields definition={definition} form={form} /></Form>
    </Drawer>
  );
}
