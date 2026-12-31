import { Form, Input, Select } from 'antd';
import type { JournalBranch } from '@/domains/accounts/models/journalModels';
import {
  isSupplierType, MOBILE_PATTERN, PARTY_CODE_PATTERN, PartyMasterLimits, SUPPLIER_TYPE_LABEL, type PartyCodeMode, type PartyType, type SupplierType,
} from '../../models/partyMasterModels';

interface PartyDetailsFieldsProps {
  readonly isNew: boolean;
  readonly codeMode: PartyCodeMode;
  /** The party is used (or a walk-in): the code cannot change. */
  readonly codeLocked: boolean;
  /** Party types the user may choose (create / edit permissions). */
  readonly typeOptions: readonly PartyType[];
  /** Walk-in customers keep code, type and the fixed fields; only name and category change (PartyMaster.md §1.7). */
  readonly walkIn: boolean;
  /** Branches for the optional branch restriction; null when the user cannot list branches. */
  readonly branches: readonly JournalBranch[] | null;
}

const SUPPLIER_TYPE_OPTIONS = (Object.keys(SUPPLIER_TYPE_LABEL) as SupplierType[]).map((t) => ({ value: t, label: SUPPLIER_TYPE_LABEL[t] }));

function codeExtra(isNew: boolean, codeMode: PartyCodeMode, codeLocked: boolean): string {
  if (codeLocked) return 'Fixed: the party is used on journals or documents.';
  if (isNew && codeMode === 'Auto') return 'Leave empty to number the party automatically (C-00001 / S-00001).';
  return 'Unique in the company, ignoring letter case.';
}

/** Code: required when typed by hand (manual mode) and on every edit; empty = generated in Auto mode. */
function CodeField({ isNew, codeMode, codeLocked }: Pick<PartyDetailsFieldsProps, 'isNew' | 'codeMode' | 'codeLocked'>) {
  const required = !isNew || codeMode === 'Manual';
  return (
    <Form.Item name="code" label="Code" extra={codeExtra(isNew, codeMode, codeLocked)}
      rules={[{ required, message: 'Enter a code.' }, { pattern: PARTY_CODE_PATTERN, message: "1-30 letters, digits, '.', '-' or '_'." }]}>
      <Input maxLength={PartyMasterLimits.code} disabled={codeLocked} placeholder={required ? undefined : 'Generated on save'} />
    </Form.Item>
  );
}

/** Optional branch restriction (PartyMaster.md §1.6); kept as a hidden value when the branches cannot be listed. */
function BranchField({ branches, walkIn }: Pick<PartyDetailsFieldsProps, 'branches' | 'walkIn'>) {
  const options = (branches ?? []).filter((b) => !b.isCompany).map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }));
  return (
    <Form.Item name="branchUnitIds" label="Branches" hidden={!branches || walkIn} extra="Empty = every branch. With branches, only users of those branches see and use the party.">
      <Select mode="multiple" allowClear showSearch optionFilterProp="label" options={options} maxCount={PartyMasterLimits.maxBranches} placeholder="Every branch" />
    </Form.Item>
  );
}

/** Code, name, display name, type, supplier type, category, contact data, notes and branches (PartyMaster.md §1.1). */
export function PartyDetailsFields({ isNew, codeMode, codeLocked, typeOptions, walkIn, branches }: PartyDetailsFieldsProps) {
  const type = Form.useWatch<PartyType | undefined>('partyType') ?? 'Customer';
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-2">
      <CodeField isNew={isNew} codeMode={codeMode} codeLocked={codeLocked || walkIn} />
      <Form.Item name="partyType" label="Type" rules={[{ required: true, message: 'Choose the type.' }]}>
        <Select disabled={walkIn} options={typeOptions.map((t) => ({ value: t, label: t === 'Both' ? 'Customer and supplier' : t }))} />
      </Form.Item>
      <Form.Item name="name" label="Name" className="md:col-span-2" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={PartyMasterLimits.name} /></Form.Item>
      <Form.Item name="displayName" label="Display name" extra="Printed on documents; empty = the name." className="md:col-span-2"><Input maxLength={PartyMasterLimits.name} disabled={walkIn} /></Form.Item>
      {isSupplierType(type) && (
        <Form.Item name="supplierType" label="Supplier type" extra="Job workers are the karigars offered on orders, bills and payments." rules={[{ required: true, message: 'Choose the supplier type.' }]}>
          <Select options={SUPPLIER_TYPE_OPTIONS} />
        </Form.Item>
      )}
      <Form.Item name="category" label="Category" extra="Free code to group parties (e.g. RETAIL, WHOLESALE); also a mapping dimension."><Input maxLength={PartyMasterLimits.category} /></Form.Item>
      <Form.Item name="email" label="Email" rules={[{ type: 'email', message: 'Enter a valid email address.' }]}><Input maxLength={PartyMasterLimits.email} disabled={walkIn} /></Form.Item>
      <Form.Item name="mobile" label="Mobile" rules={[{ pattern: MOBILE_PATTERN, message: "Digits, '+' and spaces only." }]}><Input maxLength={PartyMasterLimits.mobile} disabled={walkIn} /></Form.Item>
      <Form.Item name="notes" label="Notes" className="md:col-span-2"><Input.TextArea rows={2} maxLength={PartyMasterLimits.notes} disabled={walkIn} /></Form.Item>
      <BranchField branches={branches} walkIn={walkIn} />
    </div>
  );
}
