import { DatePicker, Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance } from 'antd';
import { accountOptions, useBranchAccounts } from '../../hooks/useBranchAccounts';
import { ADVANCE_MODES, MODE_LABELS, type AdvanceMode, type SalesFormOptions } from '../../models/salesModels';
import { salesFormService } from '../../services/salesService';
import { PartySelect } from '../OrderParts';
import type { MoneyForm } from './receiptForm';

interface HeaderProps {
  readonly form: FormInstance<MoneyForm>;
  readonly options: SalesFormOptions;
  readonly customer: { readonly id: string; readonly name: string; readonly code: string } | null;
  readonly kind: 'receipt' | 'refund';
}

/** Branch (when the user has more than one) and the registered customer; changing either clears the grid. */
function PartyFields({ form, options, customer }: Omit<HeaderProps, 'kind'>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const clear = () => form.setFieldValue('allocations', {});
  return (
    <>
      {options.branches.length > 1 && (
        <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}>
          <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.name} (${b.code})` }))} onChange={() => { clear(); form.setFieldValue('bankAccountId', null); }} />
        </Form.Item>
      )}
      <Form.Item name="customerId" label="Customer" rules={[{ required: true, message: 'Choose the customer.' }]} className="md:col-span-2">
        <PartySelect unitId={unitId ?? null} current={customer} search={salesFormService.customers} placeholder="Search name, code or mobile" onChange={clear} />
      </Form.Item>
    </>
  );
}

/** Mode, the branch's cash or bank account for it, and the cheque number and date when the mode is Cheque. */
function MoneyFields({ form, kind }: Pick<HeaderProps, 'form' | 'kind'>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const mode = Form.useWatch('mode', form) as AdvanceMode | null | undefined;
  const { accounts, loading } = useBranchAccounts(unitId);
  const accountLabel = `${kind === 'receipt' ? 'Received into' : 'Paid from'} (${mode === 'Cash' ? 'cash' : 'bank'} account)`;
  return (
    <>
      <Form.Item name="mode" label="Mode" rules={[{ required: true, message: 'Choose the mode.' }]}>
        <Select onChange={() => form.setFieldValue('bankAccountId', null)} options={ADVANCE_MODES.map((m) => ({ value: m, label: MODE_LABELS[m] }))} />
      </Form.Item>
      <Form.Item name="bankAccountId" label={accountLabel} rules={[{ required: true, message: 'Choose the account.' }]}>
        <Select loading={loading} disabled={!mode} options={accountOptions(accounts, mode)} notFoundContent="No account of this kind for the branch." />
      </Form.Item>
      {mode === 'Cheque' && (
        <>
          <Form.Item name="chequeNumber" label="Cheque no." rules={[{ required: true, whitespace: true, message: 'Enter the cheque number.' }]}><Input maxLength={20} /></Form.Item>
          <Form.Item name="chequeDate" label="Cheque date"><DatePicker format="DD-MM-YYYY" className="w-full" /></Form.Item>
        </>
      )}
    </>
  );
}

/** The header of the New receipt / New refund drawers (SalesReturnsAndReceipts.md §2.1, §3): the date is today, set by the server. */
export function MoneyHeaderFields({ form, options, customer, kind }: HeaderProps) {
  const noteLabel = kind === 'receipt' ? 'Notes' : 'Reason';
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-4">
      <PartyFields form={form} options={options} customer={customer} />
      <Form.Item name="amount" label={kind === 'receipt' ? 'Amount received ₹' : 'Amount refunded ₹'} rules={[{ required: true, message: 'Enter the amount.' }]}>
        <InputNumber min={0.01} step={1000} precision={2} className="w-full" />
      </Form.Item>
      <MoneyFields form={form} kind={kind} />
      <Form.Item name="reference" label="Reference"><Input maxLength={60} placeholder="UTR, card slip, cheque no." /></Form.Item>
      <Form.Item name="note" label={noteLabel} className="md:col-span-4"
        rules={kind === 'refund' ? [{ required: true, whitespace: true, min: 3, message: 'Enter the reason for the refund (3 characters or more).' }] : []}>
        <Input.TextArea maxLength={500} autoSize={{ minRows: 1, maxRows: 3 }} />
      </Form.Item>
    </div>
  );
}
