import { Alert, Form, Input, Select } from 'antd';
import type { RuleObject } from 'antd/es/form';
import type { ReactNode } from 'react';
import {
  GSTIN_PATTERN, GSTIN_REGISTRATION_TYPES, gstinParts, PAN_PATTERN, PartyMasterLimits, REGISTRATION_TYPE_LABEL, STATE_REGISTRATION_TYPES,
  type RegistrationType, type TaxRegion,
} from '../../models/partyMasterModels';

interface PartyTaxFieldsProps {
  readonly taxRegions: readonly TaxRegion[];
  /** The stored tax ids are masked and not revealed yet: the tab is read-only. */
  readonly locked: boolean;
  /** The "Show full tax details to edit" button (or a hint when the user may not reveal). */
  readonly revealAction: ReactNode;
  readonly walkIn: boolean;
}

const REGISTRATION_OPTIONS = (Object.keys(REGISTRATION_TYPE_LABEL) as RegistrationType[]).map((t) => ({ value: t, label: REGISTRATION_TYPE_LABEL[t] }));

/** GSTIN required for Registered / Composition, not allowed for the other registration types (PartyMaster.md §1.2). */
function gstinRule(registration: RegistrationType | undefined): RuleObject {
  return {
    validator: async (_rule, value: string | null | undefined) => {
      const needsGstin = !!registration && GSTIN_REGISTRATION_TYPES.includes(registration);
      if (!value) {
        if (needsGstin) throw new Error('Registered and composition parties need a GSTIN.');
        return;
      }
      if (!needsGstin) throw new Error(`A party with registration type ${registration ?? ''} has no GSTIN.`);
      if (!GSTIN_PATTERN.test(value)) throw new Error('15 characters: 2 digits, PAN, entity number, Z and a check character.');
    },
  };
}

const toUpper = (value: string | null | undefined) => value?.toUpperCase() ?? value;

/** When the typed GSTIN is well-formed, fills the state (first 2 characters) and the PAN (characters 3–12). */
function useGstinAutofill() {
  const form = Form.useFormInstance();
  return (raw: string) => {
    const parts = gstinParts(raw.toUpperCase());
    if (parts) form.setFieldsValue({ stateCode: parts.stateCode, pan: parts.pan });
  };
}

/** Registration type, GSTIN, PAN, state (place of supply) and other tax id. */
export function PartyTaxFields({ taxRegions, locked, revealAction, walkIn }: PartyTaxFieldsProps) {
  const registration = Form.useWatch<RegistrationType | undefined>('registrationType');
  const gstin = Form.useWatch<string | null | undefined>('gstin');
  const fill = useGstinAutofill();
  const stateRequired = !!registration && STATE_REGISTRATION_TYPES.includes(registration) && !gstin;
  const disabled = locked || walkIn;
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-2">
      {locked && <Alert className="mb-4 md:col-span-2" type="info" showIcon message="Tax ids are masked" description={revealAction} />}
      {walkIn && <Alert className="mb-4 md:col-span-2" type="info" showIcon message="A walk-in customer is a consumer without GSTIN." />}
      <Form.Item name="registrationType" label="Registration type" rules={[{ required: true, message: 'Choose the registration type.' }]}><Select disabled={disabled} options={REGISTRATION_OPTIONS} /></Form.Item>
      <Form.Item name="gstin" label="GSTIN" dependencies={['registrationType']} rules={[gstinRule(registration)]} normalize={toUpper} extra="Fills the state and the PAN.">
        <Input maxLength={15} autoComplete="off" disabled={disabled} onChange={(e) => fill(e.target.value)} />
      </Form.Item>
      <Form.Item name="pan" label="PAN" normalize={toUpper} rules={[{ pattern: PAN_PATTERN, message: '10 characters: 5 letters, 4 digits, 1 letter.' }]}>
        <Input maxLength={10} autoComplete="off" disabled={disabled} />
      </Form.Item>
      <Form.Item name="stateCode" label="State (place of supply)" dependencies={['registrationType', 'gstin']} rules={[{ required: stateRequired, message: "Choose the party's state." }]}>
        <Select allowClear showSearch optionFilterProp="label" disabled={disabled} options={taxRegions.map((r) => ({ value: r.code, label: `${r.code} ${r.name}` }))} />
      </Form.Item>
      <Form.Item name="otherTaxId" label="Other tax id" extra="Any other registration, e.g. a foreign VAT number." className="md:col-span-2"><Input maxLength={PartyMasterLimits.otherTaxId} autoComplete="off" disabled={disabled} /></Form.Item>
    </div>
  );
}
