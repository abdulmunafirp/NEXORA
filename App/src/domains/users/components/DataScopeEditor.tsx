import { Alert, Button, Checkbox, Form, Radio, Switch } from 'antd';
import type { RuleObject } from 'antd/es/form';
import { useEffect } from 'react';
import type { OrganizationTreeNode } from '@/domains/organizations/models/organizationModels';
import { useAction } from '@/shared/hooks/useAction';
import { hasMixedDescendants, toFormValues, toScopeRequest, type DataScopeFormValues, type UserDataScopes } from '../models/dataScopeModels';
import { dataScopeService } from '../services/userService';
import { StoredUnitTags, UnitScopeTree } from './UnitScopeTree';

interface DataScopeEditorProps {
  readonly data: UserDataScopes;
  /** The organisation's units, or null when the user may not view the organisation tree. */
  readonly subtree: OrganizationTreeNode | null;
  readonly editable: boolean;
  readonly onSaved: (saved: UserDataScopes) => void;
}

const atLeastOneUnit = {
  validator: (_: RuleObject, value: readonly string[] | undefined) =>
    value && value.length > 0 ? Promise.resolve() : Promise.reject(new Error('Select at least one unit, or choose the whole organisation.')),
};

function UnitsSection({ data, subtree, editable }: Omit<DataScopeEditorProps, 'onSaved'>) {
  return (
    <>
      {hasMixedDescendants(data.scopes) && <Alert className="mb-3" type="warning" showIcon message="The stored units differ in “include units below”. Saving applies the switch below to all of them." />}
      {!subtree && <Alert className="mb-3" type="info" showIcon message="Changing the units needs permission to view organisations." />}
      <Form.Item name="unitIds" label="Units" rules={[atLeastOneUnit]}>
        {subtree ? <UnitScopeTree root={subtree} disabled={!editable} /> : <StoredUnitTags scopes={data.scopes} />}
      </Form.Item>
      <Form.Item name="includeDescendants" label="Include units below the selected ones" valuePropName="checked">
        <Switch />
      </Form.Item>
    </>
  );
}

/**
 * The Data access form (DataAccessScopes.md §1.4): whole organisation or selected units, and the own/assigned
 * restrictions. Saving replaces the complete set for the organisation; it applies on the user's next request.
 */
export function DataScopeEditor({ data, subtree, editable, onSaved }: DataScopeEditorProps) {
  const [form] = Form.useForm<DataScopeFormValues>();
  const mode = Form.useWatch('mode', form);
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(toFormValues(data.scopes)), [form, data]);
  const save = (values: DataScopeFormValues) => void run(() => dataScopeService.replace(data.userId, data.organizationId, toScopeRequest(values)), {
    success: 'Data access saved. It applies on the user\'s next request.',
  }).then((saved) => saved && onSaved(saved));

  return (
    <Form<DataScopeFormValues> form={form} layout="vertical" onFinish={save} disabled={busy || !editable} initialValues={toFormValues(data.scopes)}>
      <Form.Item name="mode" label="Units the user can see">
        <Radio.Group options={[{ value: 'whole', label: 'Whole organisation' }, { value: 'units', label: 'Selected units' }]} />
      </Form.Item>
      {mode === 'units' && <UnitsSection data={data} subtree={subtree} editable={editable && !busy} />}
      <Form.Item name="ownOnly" valuePropName="checked" className="mb-1">
        <Checkbox>Own records only (records the user created)</Checkbox>
      </Form.Item>
      <Form.Item name="assignedOnly" valuePropName="checked" extra="With both boxes ticked the user sees records they created or that are assigned to them.">
        <Checkbox>Assigned records only</Checkbox>
      </Form.Item>
      {editable && <Button type="primary" htmlType="submit" loading={busy}>Save data access</Button>}
    </Form>
  );
}
