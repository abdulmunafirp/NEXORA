import { Alert, Button, DatePicker, Drawer, Form, Input, Popconfirm, Select } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { REGISTRATION_TYPES, TaxLimits, type TaxRegistration, type TaxRegistrationDetails, type TaxRegistrationType, type TaxUnit } from '../../models/taxModels';
import { taxService } from '../../services/taxService';

interface TaxRegistrationDrawerProps {
  /** The registration to open, or null for a new one. */
  readonly registration: TaxRegistration | null;
  readonly units: readonly TaxUnit[];
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

interface RegistrationValues {
  readonly unitId: string;
  readonly gstin: string;
  readonly registrationType: TaxRegistrationType;
  readonly legalName: string;
  readonly tradeName?: string | undefined;
  readonly effectiveFrom: Dayjs;
  readonly effectiveTo?: Dayjs | null;
}

function toDetails(values: RegistrationValues): TaxRegistrationDetails {
  return {
    registrationType: values.registrationType, legalName: values.legalName.trim(), tradeName: values.tradeName?.trim() || null,
    effectiveFrom: values.effectiveFrom.format('YYYY-MM-DD'), effectiveTo: values.effectiveTo ? values.effectiveTo.format('YYYY-MM-DD') : null,
  };
}

function save(registration: TaxRegistration | null, values: RegistrationValues) {
  if (registration) return taxService.updateRegistration(registration, toDetails(values));
  return taxService.createRegistration({ ...toDetails(values), unitId: values.unitId, gstin: values.gstin.trim().toUpperCase() });
}

function toValues(registration: TaxRegistration): Partial<RegistrationValues> {
  return {
    ...registration, gstin: registration.gstinMasked, tradeName: registration.tradeName ?? undefined,
    effectiveFrom: dayjs(registration.effectiveFrom), effectiveTo: registration.effectiveTo ? dayjs(registration.effectiveTo) : null,
  };
}

function initialValues(units: readonly TaxUnit[]): Partial<RegistrationValues> {
  const company = units.find((u) => u.isCompany);
  return company ? { registrationType: 'Regular', unitId: company.id } : { registrationType: 'Regular' };
}

/** The GSTIN stays masked; configurers can show it (audited). It cannot change after saving (T5). */
function GstinField({ registration }: { readonly registration: TaxRegistration | null }) {
  const [full, setFull] = useState<string | null>(null);
  const { run } = useAction();
  const reveal = () => registration && void run(() => taxService.revealGstin(registration.id)).then((r) => r && setFull(r.gstin));
  if (registration) {
    const show = <Button size="small" type="link" className="p-0!" onClick={reveal}>Show full GSTIN</Button>;
    return <Form.Item label="GSTIN" extra={full ? 'Fixed after saving.' : show}><Input value={full ?? registration.gstinMasked} disabled /></Form.Item>;
  }
  return (
    <Form.Item name="gstin" label="GSTIN" rules={[{ required: true, len: TaxLimits.gstin, message: 'Enter the 15-character GSTIN.' }]} extra="The first two digits are the state code; the last character is checked.">
      <Input maxLength={TaxLimits.gstin} autoComplete="off" className="uppercase" />
    </Form.Item>
  );
}

function RegistrationFields({ registration, units }: { readonly registration: TaxRegistration | null; readonly units: readonly TaxUnit[] }) {
  const unitOptions = units.filter((u) => u.active || u.id === registration?.unitId).map((u) => ({ value: u.id, label: `${u.code} ${u.name}${u.isCompany ? ' (company)' : ''}` }));
  return (
    <>
      <Form.Item name="unitId" label="Company / branch" rules={[{ required: true, message: 'Choose the unit.' }]} extra="Branches without their own registration use the nearest one above them.">
        <Select showSearch optionFilterProp="label" options={unitOptions} disabled={!!registration} />
      </Form.Item>
      <GstinField registration={registration} />
      <Form.Item name="registrationType" label="Type" rules={[{ required: true }]}><Select options={[...REGISTRATION_TYPES]} /></Form.Item>
      <Form.Item name="legalName" label="Legal name" rules={[{ required: true, whitespace: true, message: 'Enter the legal name.' }]}><Input maxLength={TaxLimits.legalName} /></Form.Item>
      <Form.Item name="tradeName" label="Trade name"><Input maxLength={TaxLimits.legalName} /></Form.Item>
      <div className="grid gap-x-4 md:grid-cols-2">
        <Form.Item name="effectiveFrom" label="In force from" rules={[{ required: true, message: 'Choose the date.' }]}><DatePicker className="w-full" format={datePattern()} /></Form.Item>
        <Form.Item name="effectiveTo" label="In force to" extra="Empty while the registration is open."><DatePicker className="w-full" format={datePattern()} /></Form.Item>
      </div>
    </>
  );
}

function StatusAction({ registration, onSaved }: { readonly registration: TaxRegistration; readonly onSaved: () => void }) {
  const { run, busy } = useAction();
  const action = registration.active ? 'deactivate' : 'reactivate';
  return (
    <Popconfirm title={registration.active ? 'Deactivate? Documents of this unit then use the registration above it.' : 'Reactivate this registration?'}
      onConfirm={() => void run(() => taxService.setRegistrationStatus(registration, action), { success: 'Status changed.' }).then((r) => r && onSaved())}>
      <Button danger={registration.active} loading={busy}>{registration.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

/** Create a GST registration, or edit / close one (TaxConfiguration.md §1.1). */
export function TaxRegistrationDrawer({ registration, units, onClose, onSaved }: TaxRegistrationDrawerProps) {
  const size = useDrawerSize(640);
  const [form] = Form.useForm<RegistrationValues>();
  const { run, busy } = useAction();
  const editable = usePermissions().has(AccountsPermissions.taxConfigure);
  useEffect(() => form.setFieldsValue(registration ? toValues(registration) : initialValues(units)), [form, registration, units]);
  const submit = (values: RegistrationValues) => void run(() => save(registration, values), { success: 'Registration saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  return (
    <Drawer open title={registration ? `${registration.unitCode} ${registration.unitName} — ${registration.gstinMasked}` : 'New tax registration'} onClose={onClose} size={size} destroyOnHidden
      extra={registration && editable ? <StatusAction registration={registration} onSaved={onSaved} /> : null}>
      {registration && <Alert className="mb-4" type="info" showIcon message={`State ${registration.stateCode} ${registration.stateName} (from the GSTIN).`} />}
      <Form form={form} layout="vertical" onFinish={submit} disabled={!editable || busy}>
        <RegistrationFields registration={registration} units={units} />
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
    </Drawer>
  );
}
