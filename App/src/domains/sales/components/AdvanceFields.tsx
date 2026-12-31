import { Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance } from 'antd';
import { accountOptions, useBranchAccounts } from '../hooks/useBranchAccounts';
import { ADVANCE_MODES, MODE_LABELS, formatMoney, type AdvanceMode } from '../models/salesModels';

interface AdvanceFieldsProps {
  readonly form: FormInstance;
  /** Where the advance sits in the form: ['advance'] in the New order drawer, [] in the Receive advance dialog. */
  readonly path: readonly string[];
  readonly unitId: string | null | undefined;
  readonly suggested?: number | null;
  /** In the drawer the advance is optional: mode and account are needed once an amount is entered. */
  readonly optional?: boolean;
}

/** Amount, mode, account of the branch and reference of an advance (SalesOrders.md §3; no GST on advances). */
export function AdvanceFields({ form, path, unitId, suggested, optional }: AdvanceFieldsProps) {
  const name = (field: string) => [...path, field];
  const mode = Form.useWatch(name('mode'), form) as AdvanceMode | null | undefined;
  const amount = Form.useWatch(name('amount'), form) as number | null | undefined;
  const { accounts, loading } = useBranchAccounts(unitId);
  const needed = !optional || (amount ?? 0) > 0;
  const hint = suggested ? `Suggested ${formatMoney(suggested)}` : undefined;
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-4">
      <Form.Item name={name('amount')} label="Advance ₹" extra={hint} rules={[{ required: !optional, message: 'Enter the amount.' }]}>
        <InputNumber min={0.01} step={1000} precision={2} className="w-full" placeholder={optional ? 'None' : undefined} />
      </Form.Item>
      <Form.Item name={name('mode')} label="Mode" rules={[{ required: needed, message: 'Choose the mode.' }]}>
        <Select allowClear={optional === true} onChange={() => form.setFieldValue(name('bankAccountId'), null)}
          options={ADVANCE_MODES.map((m) => ({ value: m, label: MODE_LABELS[m] }))} />
      </Form.Item>
      <Form.Item name={name('bankAccountId')} label={mode === 'Cash' ? 'Cash account' : 'Bank account'} rules={[{ required: needed, message: 'Choose the account.' }]}>
        <Select loading={loading} disabled={!mode} options={accountOptions(accounts, mode)} notFoundContent="No account of this kind for the branch." />
      </Form.Item>
      <Form.Item name={name('reference')} label="Reference"><Input maxLength={60} placeholder="UTR, card slip, cheque no." /></Form.Item>
    </div>
  );
}
