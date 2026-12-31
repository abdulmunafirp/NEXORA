import { Form, Input, Segmented, Select } from 'antd';
import type { FormInstance } from 'antd';
import type { OldGoldAccountOption, OldGoldFormOptions, OldGoldReceipt, OldGoldSettlement } from '../../models/oldGoldModels';
import { ADVANCE_MODES, MODE_LABELS, accountKindOf, type AdvanceMode, type BranchOption } from '../../models/salesModels';
import { salesFormService } from '../../services/salesService';
import { PartySelect } from '../OrderParts';
import type { OldGoldCustomerMode, OldGoldForm } from './oldGoldForm';

interface HeaderProps {
  readonly form: FormInstance<OldGoldForm>;
  readonly branches: readonly BranchOption[];
  readonly options: OldGoldFormOptions | null;
  readonly current: OldGoldReceipt | null;
}

const accountOptionsOf = (accounts: readonly OldGoldAccountOption[], mode: AdvanceMode | null | undefined) =>
  accounts.filter((a) => a.kind === accountKindOf(mode)).map((a) => ({ value: a.id, label: a.name }));

/** Walk-in name and mobile (mobile 10 digits; KYC asks for it above the threshold). */
function WalkInFields({ hasWalkIn }: { readonly hasWalkIn: boolean }) {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="walkInName" label="Seller's name" rules={[{ required: true, whitespace: true, message: "Enter the seller's name." }]}>
        <Input maxLength={200} autoComplete="off" />
      </Form.Item>
      <Form.Item name="walkInMobile" label="Mobile" rules={[{ required: true, message: 'Enter the mobile number.' }, { pattern: /^[0-9]{10}$/, message: 'The mobile number has 10 digits.' }]}>
        <Input maxLength={10} inputMode="numeric" autoComplete="off" />
      </Form.Item>
      {!hasWalkIn && <div className="mt-7 text-red-600">The branch has no walk-in customer; create it in Parties or choose a customer.</div>}
    </div>
  );
}

/** Walk-in (paid out only) or a registered customer. */
function CustomerFields({ form, options, current }: Omit<HeaderProps, 'branches'>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const mode = (Form.useWatch('customerMode', form) as OldGoldCustomerMode | undefined) ?? 'walkIn';
  const customer = current && !current.isWalkIn ? { id: current.customerId, name: current.customerName, code: current.customerCode } : null;
  const onMode = (m: OldGoldCustomerMode) => { if (m === 'walkIn') form.setFieldsValue({ settlement: 'PayOut', orderId: null }); };
  return (
    <>
      <Form.Item name="customerMode" label="Seller"><Segmented onChange={(v) => onMode(v as OldGoldCustomerMode)}
        options={[{ value: 'walkIn', label: 'Walk-in' }, { value: 'customer', label: 'Registered customer' }]} /></Form.Item>
      {mode === 'walkIn' ? <WalkInFields hasWalkIn={options?.hasWalkIn ?? true} /> : (
        <Form.Item name="customerId" label="Customer" rules={[{ required: true, message: 'Choose the customer.' }]}>
          <PartySelect unitId={unitId ?? null} current={customer} search={salesFormService.customers} placeholder="Search name, code or mobile" />
        </Form.Item>
      )}
    </>
  );
}

/** PayOut: mode, the account it is paid from and a reference. MetalCredit: optionally the customer's Custom order it is held for. */
function SettlementFields({ form, options }: { readonly form: FormInstance<OldGoldForm>; readonly options: OldGoldFormOptions | null }) {
  const settlement = Form.useWatch('settlement', form) as OldGoldSettlement | undefined;
  const mode = Form.useWatch('paymentMode', form) as AdvanceMode | null | undefined;
  if (settlement === 'MetalCredit') {
    return (
      <Form.Item name="orderId" label="For the Custom order (optional)">
        <Select allowClear options={(options?.orders ?? []).map((o) => ({ value: o.id, label: o.name ? `${o.code} · ${o.name}` : o.code }))} notFoundContent="No open Custom order." />
      </Form.Item>
    );
  }
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="paymentMode" label="Paid by" rules={[{ required: true, message: 'Choose how it is paid.' }]}>
        <Select options={ADVANCE_MODES.map((m) => ({ value: m, label: MODE_LABELS[m] }))} onChange={() => form.setFieldValue('bankAccountId', null)} />
      </Form.Item>
      <Form.Item name="bankAccountId" label={mode === 'Cash' ? 'Cash account' : 'Bank account'} rules={[{ required: true, message: 'Choose the account.' }]}>
        <Select options={accountOptionsOf(options?.bankAccounts ?? [], mode)} notFoundContent="No account of this kind for the branch." />
      </Form.Item>
      <Form.Item name="paymentReference" label="Reference"><Input maxLength={60} disabled={mode === 'Cash'} /></Form.Item>
    </div>
  );
}

/** Branch, seller, settlement, receiving location and how it is paid (OldGoldExchange.md §1.2). */
export function OldGoldHeaderFields({ form, branches, options, current }: HeaderProps) {
  const mode = (Form.useWatch('customerMode', form) as OldGoldCustomerMode | undefined) ?? 'walkIn';
  const onBranch = () => form.setFieldsValue({ locationId: null, bankAccountId: null, orderId: null, customerId: null, lines: [{ pieces: 1, lessWeight: 0 }] });
  return (
    <div className="flex flex-col gap-1">
      <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
        <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]} hidden={branches.length <= 1}>
          <Select options={branches.map((b) => ({ value: b.id, label: `${b.name} (${b.code})` }))} onChange={onBranch} />
        </Form.Item>
        <Form.Item name="locationId" label="Received into" rules={[{ required: true, message: 'Choose the location.' }]}>
          <Select options={(options?.locations ?? []).map((l) => ({ value: l.id, label: `${l.name} (${l.code})` }))} notFoundContent="No receiving location for the branch." />
        </Form.Item>
        <Form.Item name="settlement" label="Settlement" rules={[{ required: true, message: 'Choose the settlement.' }]}>
          <Segmented options={[{ value: 'PayOut', label: 'Pay out' }, { value: 'MetalCredit', label: 'Metal credit', disabled: mode === 'walkIn' }]} />
        </Form.Item>
      </div>
      <CustomerFields form={form} options={options} current={current} />
      <SettlementFields form={form} options={options} />
    </div>
  );
}
