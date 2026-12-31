import { Button, Drawer, Form, Input, Popconfirm, Select } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { HSN_KINDS, TaxLimits, type HsnCode, type HsnCodeDetails, type HsnKind, type TaxCode } from '../../models/taxModels';
import { taxService } from '../../services/taxService';

interface HsnCodeDrawerProps {
  /** The code to open, or null for a new one. */
  readonly hsn: HsnCode | null;
  readonly taxCodes: readonly TaxCode[];
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

/** HSN codes take goods tax codes, SAC codes service tax codes; only active codes can be chosen (TaxConfiguration.md §1.3). */
function taxCodeOptions(taxCodes: readonly TaxCode[], kind: HsnKind, current: string | undefined) {
  const wanted = kind === 'SAC' ? 'Service' : 'Goods';
  return taxCodes.filter((c) => c.kind === wanted && (c.active || c.id === current)).map((c) => ({ value: c.id, label: `${c.code} — ${c.name}` }));
}

function StatusAction({ hsn, onSaved }: { readonly hsn: HsnCode; readonly onSaved: () => void }) {
  const { run, busy } = useAction();
  const action = hsn.active ? 'deactivate' : 'reactivate';
  return (
    <Popconfirm title={hsn.active ? 'Deactivate? Documents can no longer choose this code.' : 'Reactivate this code?'}
      onConfirm={() => void run(() => taxService.setHsnStatus(hsn, action), { success: 'Status changed.' }).then((r) => r && onSaved())}>
      <Button danger={hsn.active} loading={busy}>{hsn.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

/** Create or edit an HSN / SAC code with its default tax code. */
export function HsnCodeDrawer({ hsn, taxCodes, onClose, onSaved }: HsnCodeDrawerProps) {
  const size = useDrawerSize(560);
  const [form] = Form.useForm<HsnCodeDetails>();
  const { run, busy } = useAction();
  const editable = usePermissions().has(AccountsPermissions.taxConfigure);
  const kind = Form.useWatch<HsnKind | undefined>('kind', form) ?? 'HSN';
  useEffect(() => form.setFieldsValue(hsn ?? { kind: 'HSN' }), [form, hsn]);
  const save = (values: HsnCodeDetails) => {
    const details = { ...values, code: values.code.trim(), description: values.description.trim() };
    void run(() => (hsn ? taxService.updateHsn(hsn, details) : taxService.createHsn(details)), { success: 'Code saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  };
  return (
    <Drawer open title={hsn ? `${hsn.kind} ${hsn.code}` : 'New HSN / SAC code'} onClose={onClose} size={size} destroyOnHidden extra={hsn && editable ? <StatusAction hsn={hsn} onSaved={onSaved} /> : null}>
      <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
        <Form.Item name="kind" label="Kind" rules={[{ required: true }]}><Select options={[...HSN_KINDS]} onChange={() => form.setFieldValue('defaultTaxCodeId', undefined)} /></Form.Item>
        <Form.Item name="code" label="Code" rules={[{ required: true, pattern: /^\d{4,8}$/, message: 'Enter 4 to 8 digits.' }]} extra={kind === 'SAC' ? 'SAC codes start with 99.' : 'Goods codes, e.g. 7113.'}>
          <Input maxLength={TaxLimits.hsn} inputMode="numeric" />
        </Form.Item>
        <Form.Item name="description" label="Description" rules={[{ required: true, whitespace: true, message: 'Enter a description.' }]}><Input.TextArea maxLength={TaxLimits.description} rows={3} /></Form.Item>
        <Form.Item name="defaultTaxCodeId" label="Default tax code" rules={[{ required: true, message: 'Choose the tax code.' }]}>
          <Select showSearch optionFilterProp="label" options={taxCodeOptions(taxCodes, kind, hsn?.defaultTaxCodeId)} notFoundContent="No active tax code of this kind" />
        </Form.Item>
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
    </Drawer>
  );
}
