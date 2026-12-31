import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance, FormListFieldData } from 'antd';
import { accountOptions, useBranchAccounts } from '../../hooks/useBranchAccounts';
import { RETURN_TENDER_LABELS, RETURN_TENDER_MODES, type ReturnTenderMode } from '../../models/returnModels';
import type { AdvanceMode, SalesBankAccount } from '../../models/salesModels';
import type { ReturnForm } from './returnForm';

/** Credit is left only for named customers (a walk-in is refunded in full). */
const modeOptions = (creditAllowed: boolean) =>
  RETURN_TENDER_MODES.filter((m) => creditAllowed || m !== 'Credit').map((m) => ({ value: m, label: RETURN_TENDER_LABELS[m] }));

interface RowProps {
  readonly form: FormInstance<ReturnForm>;
  readonly field: FormListFieldData;
  readonly creditAllowed: boolean;
  readonly accounts: readonly SalesBankAccount[];
  readonly onRemove: (() => void) | null;
}

/** One refund: mode, amount, the bank or cash account it is paid from and a reference; or the credit kept on account. */
function TenderRow({ form, field, creditAllowed, accounts, onRemove }: RowProps) {
  const mode = Form.useWatch(['tenders', field.name, 'mode'], form) as ReturnTenderMode | null | undefined;
  const money = !!mode && mode !== 'Credit';
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-[200px_160px_1fr_180px_32px]">
      <Form.Item name={[field.name, 'mode']} label="Settled by" rules={[{ required: true, message: 'Choose how.' }]}>
        <Select options={modeOptions(creditAllowed)} />
      </Form.Item>
      <Form.Item name={[field.name, 'amount']} label="Amount" rules={[{ required: true, message: 'Enter the amount.' }]}>
        <InputNumber min={0.01} precision={2} className="w-full" />
      </Form.Item>
      {money ? (
        <Form.Item name={[field.name, 'bankAccountId']} label={mode === 'Cash' ? 'Cash account' : 'Bank account'} rules={[{ required: true, message: 'Choose the account.' }]}>
          <Select options={accountOptions(accounts, mode as AdvanceMode)} notFoundContent="No account of this kind for the branch." />
        </Form.Item>
      ) : <div className="mt-7 text-ink-muted">{mode === 'Credit' ? 'Stays open as a credit note: adjusted on a later invoice or refunded.' : ''}</div>}
      <Form.Item name={[field.name, 'reference']} label="Reference"><Input maxLength={100} disabled={!money} /></Form.Item>
      <div className="mt-7">{onRemove && <Button type="text" icon={<DeleteOutlined />} aria-label="Remove" onClick={onRemove} />}</div>
    </div>
  );
}

/** How the credit note is settled: refunds (up to what was paid) and the credit left; they must add up to the credit note total. */
export function ReturnTenders({ form, unitId, creditAllowed }: { readonly form: FormInstance<ReturnForm>; readonly unitId: string; readonly creditAllowed: boolean }) {
  const { accounts } = useBranchAccounts(unitId);
  return (
    <Form.List name="tenders">
      {(fields, { add, remove }) => (
        <div className="flex flex-col">
          {fields.map((field) => (
            <TenderRow key={field.key} form={form} field={field} creditAllowed={creditAllowed} accounts={accounts} onRemove={fields.length > 1 ? () => remove(field.name) : null} />
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add({ mode: null, amount: null })} disabled={fields.length >= 10} className="self-start">Add refund / credit</Button>
        </div>
      )}
    </Form.List>
  );
}
