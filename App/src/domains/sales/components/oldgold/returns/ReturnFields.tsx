import { Form, Input, InputNumber, Segmented, Select } from 'antd';
import type { FormInstance } from 'antd';
import type { OldGoldReturn, OldGoldReturnFormOptions, OldGoldReturnMode } from '../../../models/oldGoldReturnModels';
import { OLD_GOLD_RETURN_MODES, RETURN_BANK_MODES, RETURN_MODE_LABELS } from '../../../models/oldGoldReturnModels';
import { MODE_LABELS, formatWeight, type BranchOption } from '../../../models/salesModels';
import { salesFormService } from '../../../services/salesService';
import { PartySelect } from '../../OrderParts';
import type { ReturnForm } from './returnForm';

interface FieldsProps {
  readonly form: FormInstance<ReturnForm>;
  readonly branches: readonly BranchOption[];
  readonly options: OldGoldReturnFormOptions | null;
  readonly current: OldGoldReturn | null;
}

/** Cash: the branch's cash account. Bank: how it is paid, the bank account and a reference. Gold: nothing (the lots follow). */
function PaymentFields({ form, options }: { readonly form: FormInstance<ReturnForm>; readonly options: OldGoldReturnFormOptions | null }) {
  const mode = Form.useWatch('mode', form) as OldGoldReturnMode | null | undefined;
  if (mode !== 'Cash' && mode !== 'Bank') return null;
  const kind = mode === 'Cash' ? 'Cash' : 'Bank';
  const accounts = (options?.bankAccounts ?? []).filter((a) => a.kind === kind).map((a) => ({ value: a.id, label: a.name }));
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      {mode === 'Bank' && (
        <Form.Item name="paymentMode" label="Paid by" rules={[{ required: true, message: 'Choose how it is paid.' }]}>
          <Select options={RETURN_BANK_MODES.map((m) => ({ value: m, label: MODE_LABELS[m] }))} />
        </Form.Item>)}
      <Form.Item name="bankAccountId" label={mode === 'Cash' ? 'Cash account' : 'Bank account'} rules={[{ required: true, message: 'Choose the account.' }]}>
        <Select options={accounts} notFoundContent="No account of this kind for the branch." />
      </Form.Item>
      {mode === 'Bank' && <Form.Item name="paymentReference" label="Reference"><Input maxLength={60} /></Form.Item>}
    </div>
  );
}

/** The metal of one of the customer's open balances (available = less the returns waiting for approval) and the fine weight returned. */
function BalanceFields({ form, options }: { readonly form: FormInstance<ReturnForm>; readonly options: OldGoldReturnFormOptions | null }) {
  const metalId = Form.useWatch('metalId', form) as string | null | undefined;
  const balances = options?.balances ?? [];
  const available = balances.find((b) => b.metalId === metalId)?.availableFine;
  const metals = balances.map((b) => ({ value: b.metalId, label: `${b.metalCode} · ${formatWeight(b.availableFine)} g available` }));
  return (
    <>
      <Form.Item name="metalId" label="Balance" rules={[{ required: true, message: 'Choose the metal balance.' }]}>
        <Select options={metals} onChange={() => form.setFieldsValue({ lines: [{}] })} notFoundContent="The customer holds no open balance at this branch." />
      </Form.Item>
      <Form.Item name="fineWeight" label="Fine weight returned (g)" rules={[{ required: true, message: 'Enter the fine weight.' }]}
        extra={available === undefined ? null : `Up to ${formatWeight(available)} g.`}>
        <InputNumber min={0.001} {...(available === undefined ? {} : { max: available })} precision={3} step={0.001} className="w-full" />
      </Form.Item>
    </>
  );
}

/** Branch, customer, balance, fine weight, mode and how it is paid (OldGoldExchange.md §3.1). */
export function ReturnFields({ form, branches, options, current }: FieldsProps) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const customer = current ? { id: current.customerId, name: current.customerName, code: current.customerCode } : null;
  const reset = { metalId: null, fineWeight: null, bankAccountId: null, lines: [{}] };
  return (
    <div className="flex flex-col gap-1">
      <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
        <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]} hidden={branches.length <= 1}>
          <Select options={branches.map((b) => ({ value: b.id, label: `${b.name} (${b.code})` }))} onChange={() => form.setFieldsValue({ ...reset, customerId: null })} />
        </Form.Item>
        <Form.Item name="customerId" label="Customer" rules={[{ required: true, message: 'Choose the customer.' }]}>
          <PartySelect unitId={unitId ?? null} current={customer} search={salesFormService.customers} placeholder="Search name, code or mobile" onChange={() => form.setFieldsValue(reset)} />
        </Form.Item>
        <BalanceFields form={form} options={options} />
      </div>
      <Form.Item name="mode" label="Returned as" rules={[{ required: true, message: 'Choose how the balance is returned.' }]}>
        <Segmented options={OLD_GOLD_RETURN_MODES.map((m) => ({ value: m, label: RETURN_MODE_LABELS[m] }))} onChange={() => form.setFieldsValue({ bankAccountId: null, paymentMode: null })} />
      </Form.Item>
      <PaymentFields form={form} options={options} />
    </div>
  );
}
