import { Form, Input, Select } from 'antd';
import { OrganizationLimits, type Currency } from '../models/organizationModels';
import { AddressListField } from './AddressListField';

interface OrganizationFieldsProps {
  readonly currencies: readonly Currency[];
  /** Financial entities (companies) need a base currency; other units must not have one. */
  readonly isFinancialEntity: boolean;
  readonly currencyLocked?: boolean;
}

/** Editable details shared by the create dialog and the detail form. */
export function OrganizationFields({ currencies, isFinancialEntity, currencyLocked = false }: OrganizationFieldsProps) {
  const currencyOptions = currencies.map((c) => ({ value: c.code, label: `${c.code} – ${c.name}` }));
  return (
    <>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }, { max: OrganizationLimits.name }]}>
        <Input maxLength={OrganizationLimits.name} />
      </Form.Item>
      <Form.Item name="legalName" label="Legal name" rules={[{ max: OrganizationLimits.legalName }]}>
        <Input maxLength={OrganizationLimits.legalName} />
      </Form.Item>
      <Form.Item name="registrationNumber" label="Registration / tax number" rules={[{ max: OrganizationLimits.registrationNumber }]}>
        <Input maxLength={OrganizationLimits.registrationNumber} />
      </Form.Item>
      {isFinancialEntity && (
        <Form.Item name="baseCurrencyCode" label="Base currency" rules={[{ required: true, message: 'Choose the base currency.' }]} extra={currencyLocked ? 'Locked: accounting data exists.' : undefined}>
          <Select showSearch options={currencyOptions} optionFilterProp="label" disabled={currencyLocked} />
        </Form.Item>
      )}
      <AddressListField />
    </>
  );
}
