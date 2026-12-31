import { Button, DatePicker, Drawer, Form, Input, InputNumber, Popconfirm, Select, Space, Table, Tabs, Tag } from 'antd';
import type { Dayjs } from 'dayjs';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern, formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { TAX_CODE_KINDS, TAX_TREATMENTS, TaxLimits, formatRate, type TaxCode, type TaxCodeDetails, type TaxRateVersion, type TaxTreatment } from '../../models/taxModels';
import { taxService } from '../../services/taxService';
import { TaxRateModal } from './TaxRateModal';

interface TaxCodeDrawerProps {
  /** The code to open, or null for a new one. */
  readonly code: TaxCode | null;
  readonly onClose: () => void;
  readonly onSaved: () => void;
  /** A rate was added, changed or removed: the drawer stays open on the updated code. */
  readonly onChanged: (code: TaxCode) => void;
}

type CodeValues = TaxCodeDetails & { readonly effectiveFrom?: Dayjs; readonly ratePercent?: number; readonly cessPercent?: number | null };

function saveCode(code: TaxCode | null, values: CodeValues) {
  const details: TaxCodeDetails = { code: values.code.trim(), name: values.name.trim(), kind: values.kind, treatment: values.treatment };
  if (code) return taxService.updateCode(code, details);
  return taxService.createCode({ ...details, effectiveFrom: values.effectiveFrom?.format('YYYY-MM-DD') ?? '', ratePercent: values.ratePercent ?? 0, cessPercent: values.cessPercent ?? null });
}

/** Code, name, goods or service, treatment; a new code also takes its first rate (any date, e.g. 01-07-2017). */
function TaxCodeForm({ code, editable, onSaved }: { readonly code: TaxCode | null; readonly editable: boolean; readonly onSaved: () => void }) {
  const [form] = Form.useForm<CodeValues>();
  const { run, busy } = useAction();
  const treatment = Form.useWatch<TaxTreatment | undefined>('treatment', form) ?? 'Taxable';
  useEffect(() => form.setFieldsValue(code ?? { kind: 'Goods', treatment: 'Taxable' }), [form, code]);
  useEffect(() => { if (treatment !== 'Taxable') form.setFieldsValue({ ratePercent: 0, cessPercent: null }); }, [form, treatment]);
  const save = (values: CodeValues) => void run(() => saveCode(code, values), { success: 'Tax code saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  return (
    <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
      <Form.Item name="code" label="Code" rules={[{ required: true, whitespace: true, message: 'Enter a code.' }]} extra="Letters, digits, _ - and . only, e.g. GST3."><Input maxLength={TaxLimits.code} /></Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={TaxLimits.name} /></Form.Item>
      <Form.Item name="kind" label="Goods or service" rules={[{ required: true }]}><Select options={[...TAX_CODE_KINDS]} /></Form.Item>
      <Form.Item name="treatment" label="Treatment" rules={[{ required: true }]}><Select options={[...TAX_TREATMENTS]} /></Form.Item>
      {!code && <FirstRateFields taxable={treatment === 'Taxable'} />}
      {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
    </Form>
  );
}

function FirstRateFields({ taxable }: { readonly taxable: boolean }) {
  return (
    <>
      <Form.Item name="effectiveFrom" label="First rate starts on" rules={[{ required: true, message: 'Choose the start date.' }]}><DatePicker className="w-full" format={datePattern()} /></Form.Item>
      <Form.Item name="ratePercent" label="GST rate %" rules={[{ required: true, message: 'Enter the rate.' }]}><InputNumber min={0} max={100} precision={4} disabled={!taxable} className="w-full" /></Form.Item>
      <Form.Item name="cessPercent" label="Cess %"><InputNumber min={0} max={100} precision={4} disabled={!taxable} className="w-full" /></Form.Item>
    </>
  );
}

function RateActions({ code, rate, onEdit, onChanged }: { readonly code: TaxCode; readonly rate: TaxRateVersion; readonly onEdit: () => void; readonly onChanged: (code: TaxCode) => void }) {
  const { run, busy } = useAction();
  if (rate.inEffect) return <Tag color="default">In force — fixed</Tag>;
  const remove = () => void run(() => taxService.removeRate(code.id, rate.id), { success: 'Rate removed.' }).then((r) => r && onChanged(r));
  return (
    <Space size="small">
      <Button size="small" onClick={onEdit}>Change</Button>
      <Popconfirm title="Remove this future rate?" onConfirm={remove}><Button size="small" danger loading={busy}>Remove</Button></Popconfirm>
    </Space>
  );
}

function rateColumns(code: TaxCode, editable: boolean, onEdit: (rate: TaxRateVersion) => void, onChanged: (code: TaxCode) => void) {
  const current = code.currentRate?.id;
  return [
    { key: 'from', title: 'Starts on', width: 130, render: (_: unknown, r: TaxRateVersion) => <span>{formatAccountingDate(r.effectiveFrom)} {r.id === current && <Tag color="success">Today</Tag>}</span> },
    { key: 'rate', title: 'GST rate', width: 110, align: 'right' as const, render: (_: unknown, r: TaxRateVersion) => formatRate(r.ratePercent) },
    { key: 'cess', title: 'Cess', width: 100, align: 'right' as const, render: (_: unknown, r: TaxRateVersion) => formatRate(r.cessPercent) },
    ...(editable ? [{ key: 'actions', title: '', render: (_: unknown, r: TaxRateVersion) => <RateActions code={code} rate={r} onEdit={() => onEdit(r)} onChanged={onChanged} /> }] : []),
  ];
}

/** Every version of the rate; only future versions can change (TaxConfiguration.md §1.2). */
function RatesTab({ code, editable, onChanged }: { readonly code: TaxCode; readonly editable: boolean; readonly onChanged: (code: TaxCode) => void }) {
  const [editing, setEditing] = useState<TaxRateVersion | null | undefined>(undefined);
  const saved = (updated: TaxCode) => { setEditing(undefined); onChanged(updated); };
  const rates = [...code.rates].sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom));
  return (
    <div className="flex flex-col gap-3">
      {editable && <div><Button type="primary" onClick={() => setEditing(null)}>Add future rate</Button></div>}
      <Table<TaxRateVersion> rowKey={(r) => r.id} size="small" pagination={false} dataSource={rates} columns={rateColumns(code, editable, setEditing, onChanged)} />
      {editing !== undefined && <TaxRateModal code={code} rate={editing} onClose={() => setEditing(undefined)} onSaved={saved} />}
    </div>
  );
}

function StatusAction({ code, onSaved }: { readonly code: TaxCode; readonly onSaved: () => void }) {
  const { run, busy } = useAction();
  const action = code.active ? 'deactivate' : 'reactivate';
  return (
    <Popconfirm title={code.active ? 'Deactivate? Documents can no longer choose this code.' : 'Reactivate this code?'}
      onConfirm={() => void run(() => taxService.setCodeStatus(code, action), { success: 'Status changed.' }).then((r) => r && onSaved())}>
      <Button danger={code.active} loading={busy}>{code.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

/** Create a tax code, or view / edit one with its rate history. */
export function TaxCodeDrawer({ code, onClose, onSaved, onChanged }: TaxCodeDrawerProps) {
  const size = useDrawerSize(720);
  const editable = usePermissions().has(AccountsPermissions.taxConfigure);
  const form = <TaxCodeForm code={code} editable={editable} onSaved={onSaved} />;
  const tabs = code && [{ key: 'details', label: 'Details', children: form }, { key: 'rates', label: 'Rate history', children: <RatesTab code={code} editable={editable} onChanged={onChanged} /> }];
  return (
    <Drawer open title={code ? `${code.code} ${code.name}` : 'New tax code'} onClose={onClose} size={size} destroyOnHidden extra={code && editable ? <StatusAction code={code} onSaved={onSaved} /> : null}>
      {tabs ? <Tabs items={tabs} /> : form}
    </Drawer>
  );
}
