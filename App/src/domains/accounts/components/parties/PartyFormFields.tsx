import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Radio, Select } from 'antd';
import { IconAction } from '@/shared/components/IconAction';
import type { PostableAccount } from '../../models/journalModels';
import { MAX_PARTY_CONTROL_ACCOUNTS, PARTY_CODE_PATTERN, PARTY_TYPES, PartyLimits, type AddressType, type PartyType } from '../../models/partyModels';

interface PartyFormFieldsProps {
  readonly accounts: readonly PostableAccount[];
  readonly codeLocked: boolean;
  readonly taxIdAction: React.ReactNode;
}

const accountOptions = (accounts: readonly PostableAccount[], kind: string) =>
  accounts.filter((a) => a.controlKind === kind).map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }));

type ControlKind = 'Receivable' | 'Payable';

const FIELDS: Readonly<Record<ControlKind, { readonly list: 'receivableAccountIds' | 'payableAccountIds'; readonly default: 'receivableAccountId' | 'payableAccountId' }>> = {
  Receivable: { list: 'receivableAccountIds', default: 'receivableAccountId' },
  Payable: { list: 'payableAccountIds', default: 'payableAccountId' },
};

/**
 * Receivable or payable accounts of a party, added and removed like addresses; one of them is the default (used by
 * automatic postings and filled in on receipt / payment vouchers). The first account chosen becomes the default.
 */
type AccountRowValue = string | null | undefined;

interface ControlAccountRowProps {
  readonly kind: ControlKind;
  readonly name: number;
  readonly index: number;
  readonly ids: readonly AccountRowValue[];
  readonly defaultId: AccountRowValue;
  readonly options: readonly { value: string; label: string }[];
  readonly setDefault: (id: AccountRowValue) => void;
  readonly remove: (name: number) => void;
}

/** One account row: account (each account once per party), Default marker, remove (the default passes to the next row). */
function ControlAccountRow({ kind, name, index, ids, defaultId, options, setDefault, remove }: ControlAccountRowProps) {
  const noun = kind.toLowerCase();
  const id = ids[index];
  const isDefault = !!id && id === defaultId;
  const choose = (value: string) => { if (!defaultId || isDefault) setDefault(value); };
  const drop = () => { remove(name); if (isDefault) setDefault(ids.find((other, i) => i !== index && other)); };
  return (
    <div className="grid grid-cols-[1fr_auto_32px] items-start gap-2">
      <Form.Item name={name} rules={[{ required: true, message: `Choose the ${noun} account or remove the row.` }]} className="mb-0!">
        <Select showSearch optionFilterProp="label" placeholder={`${kind} control account`} aria-label={`${kind} account ${index + 1}`}
          options={options.map((o) => ({ ...o, disabled: ids.some((other, i) => i !== index && other === o.value) }))}
          notFoundContent={`No ${noun} control account in the chart`} onChange={choose} />
      </Form.Item>
      <Radio checked={isDefault} disabled={!id} className="pt-1" onChange={() => setDefault(id)}>Default</Radio>
      <IconAction title={`Remove ${noun} account`} tone="danger" icon={<DeleteOutlined />} onClick={drop} />
    </div>
  );
}

function ControlAccountList({ kind, accounts }: { readonly kind: ControlKind; readonly accounts: readonly PostableAccount[] }) {
  const form = Form.useFormInstance();
  const names = FIELDS[kind];
  const defaultId = Form.useWatch<AccountRowValue>(names.default, form);
  const ids = Form.useWatch<AccountRowValue[] | undefined>(names.list, form) ?? [];
  const noun = kind.toLowerCase();
  const options = accountOptions(accounts, kind);
  const setDefault = (id: AccountRowValue) => form.setFieldValue(names.default, id ?? null);
  const atLeastOne = async (_: unknown, value: AccountRowValue[] | undefined) => {
    if (!value?.some(Boolean)) throw new Error(`Add at least one ${noun} control account.`);
  };
  return (
    <Form.Item label={`${kind} accounts`} required extra={`The default ${noun} account is used by automatic postings and filled in on ${kind === 'Receivable' ? 'receipt' : 'payment'} vouchers.`}>
      <Form.Item name={names.default} hidden noStyle><Input /></Form.Item>
      <Form.List name={names.list} rules={[{ validator: atLeastOne }]}>
        {(fields, { add, remove }, { errors }) => (
          <div className="flex flex-col gap-2">
            {fields.map((field, index) => (
              <ControlAccountRow key={field.key} kind={kind} name={field.name} index={index} ids={ids} defaultId={defaultId} options={options} setDefault={setDefault} remove={remove} />
            ))}
            <Form.ErrorList errors={errors} />
            <Button icon={<PlusOutlined />} onClick={() => add()} disabled={fields.length >= MAX_PARTY_CONTROL_ACCOUNTS} className="self-start">Add {noun} account</Button>
          </div>
        )}
      </Form.List>
    </Form.Item>
  );
}

/** Code, name, type, control accounts, category, tax id, contact and credit days (ReceivablesPayables.md §1.1). */
export function PartyFormFields({ accounts, codeLocked, taxIdAction }: PartyFormFieldsProps) {
  const type = Form.useWatch<PartyType | undefined>('partyType') ?? 'Customer';
  return (
    <>
      <Form.Item name="code" label="Code" rules={[{ required: true, message: 'Enter a code.' }, { pattern: PARTY_CODE_PATTERN, message: "1-30 letters, digits, '.', '-' or '_'." }]}
        extra={codeLocked ? 'Fixed: the party is used on journals.' : 'Unique in the company, ignoring letter case.'}>
        <Input maxLength={PartyLimits.code} disabled={codeLocked} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={PartyLimits.name} /></Form.Item>
      <Form.Item name="partyType" label="Type" rules={[{ required: true }]}><Select options={PARTY_TYPES.map((t) => ({ value: t, label: t }))} /></Form.Item>
      {type !== 'Supplier' && <ControlAccountList kind="Receivable" accounts={accounts} />}
      {type !== 'Customer' && <ControlAccountList kind="Payable" accounts={accounts} />}
      <Form.Item name="category" label="Category" extra="Free code used to group parties (e.g. RETAIL, EXPORT); later also by accounting mappings."><Input maxLength={PartyLimits.category} /></Form.Item>
      <Form.Item name="taxId" label="Tax id (GSTIN / VAT no.)" extra={taxIdAction}><Input maxLength={PartyLimits.taxId} autoComplete="off" /></Form.Item>
      <Form.Item name="email" label="Email" rules={[{ type: 'email', message: 'Enter a valid email address.' }]}><Input maxLength={PartyLimits.email} /></Form.Item>
      <Form.Item name="phone" label="Phone"><Input maxLength={PartyLimits.phone} /></Form.Item>
      <Form.Item name="creditDays" label="Credit days" extra="Default due date of invoices: document date + credit days." rules={[{ required: true }]}>
        <InputNumber min={0} max={PartyLimits.maxCreditDays} className="w-full" />
      </Form.Item>
    </>
  );
}

/** One address per type (shared address model of Phase 1). */
export function PartyAddressList({ addressTypes }: { readonly addressTypes: readonly AddressType[] }) {
  return (
    <Form.List name="addresses">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((field) => (
            <div key={field.key} className="grid grid-cols-1 gap-2 rounded border border-line p-2 md:grid-cols-2">
              <Form.Item name={[field.name, 'addressTypeCode']} rules={[{ required: true, message: 'Choose the type.' }]} className="mb-0!">
                <Select placeholder="Address type" options={addressTypes.map((t) => ({ value: t.code, label: t.name }))} />
              </Form.Item>
              <div className="flex justify-end"><IconAction title="Remove address" tone="danger" icon={<DeleteOutlined />} onClick={() => remove(field.name)} /></div>
              <Form.Item name={[field.name, 'line1']} rules={[{ required: true, message: 'Address line 1 is required.' }]} className="mb-0! md:col-span-2"><Input placeholder="Address line 1" /></Form.Item>
              <Form.Item name={[field.name, 'line2']} className="mb-0! md:col-span-2"><Input placeholder="Address line 2" /></Form.Item>
              <Form.Item name={[field.name, 'city']} className="mb-0!"><Input placeholder="City" /></Form.Item>
              <Form.Item name={[field.name, 'region']} className="mb-0!"><Input placeholder="State / region" /></Form.Item>
              <Form.Item name={[field.name, 'postalCode']} className="mb-0!"><Input placeholder="Postal code" /></Form.Item>
              <Form.Item name={[field.name, 'countryCode']} className="mb-0!"><Input placeholder="Country (ISO, e.g. IN)" maxLength={2} /></Form.Item>
            </div>
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add()} className="self-start">Add address</Button>
        </div>
      )}
    </Form.List>
  );
}
