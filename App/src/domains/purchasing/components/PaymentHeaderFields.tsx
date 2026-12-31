import { DatePicker, Form, Input, InputNumber, Select } from 'antd';
import dayjs from 'dayjs';
import { MODE_LABELS, type BankAccountOption, type PartyOpenItems, type PaymentFormOptions, type PaymentMode, type SupplierPayment } from '../models/paymentModels';
import { formatMoney } from '../models/purchasingModels';
import { paymentFormService } from '../services/paymentService';
import { SupplierSelect } from './SupplierSelect';

interface HeaderProps {
  readonly options: PaymentFormOptions;
  readonly payment: SupplierPayment | null;
  readonly unitId: string | null;
  readonly mode: PaymentMode | null;
  readonly accounts: readonly BankAccountOption[];
  readonly openItems: PartyOpenItems | null;
}

/** Row 1 as on the client screen: branch, supplier / karigar with the balance, payment date (not in the future). */
function FirstRow({ options, payment, unitId, openItems }: Pick<HeaderProps, 'options' | 'payment' | 'unitId' | 'openItems'>) {
  const branches = options.branches.map((b) => ({ value: b.id, label: `${b.code} — ${b.name}` }));
  const current = payment ? { id: payment.partyId, name: payment.partyName, code: payment.partyCode } : null;
  const balance = openItems ? `Balance ${formatMoney(openItems.balance)}` : undefined;
  return (
    <div className="flex flex-wrap gap-x-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}><Select options={branches} disabled={payment !== null} style={{ width: 220 }} /></Form.Item>
      <Form.Item name="partyId" label="Supplier / karigar" extra={balance} rules={[{ required: true, message: 'Choose the supplier or karigar.' }]}>
        <SupplierSelect unitId={unitId} current={current} search={paymentFormService.suppliers} />
      </Form.Item>
      <Form.Item name="paymentDate" label="Date" rules={[{ required: true, message: 'Enter the payment date.' }]}>
        <DatePicker disabledDate={(d) => d.isAfter(dayjs(options.today), 'day')} allowClear={false} />
      </Form.Item>
    </div>
  );
}

/** Pay from (cash accounts for Cash, bank accounts otherwise; number masked), mode and the instrument fields of the mode. */
function SecondRow({ options, mode, accounts }: Pick<HeaderProps, 'options' | 'mode' | 'accounts'>) {
  const usable = accounts.filter((a) => (mode === 'Cash') === (a.kind === 'Cash'));
  const payFrom = usable.map((a) => ({ value: a.id, label: `${a.name}${a.maskedNumber ? ` · ${a.maskedNumber}` : ''}` }));
  const modes = options.modes.map((m) => ({ value: m, label: MODE_LABELS[m] }));
  const cheque = mode === 'Cheque';
  const cashHint = mode === 'Cash' && options.cashLimit > 0 ? `Cash per supplier per day at most ${formatMoney(options.cashLimit)}.` : undefined;
  return (
    <div className="flex flex-wrap gap-x-3">
      <Form.Item name="mode" label="Mode" extra={cashHint} rules={[{ required: true, message: 'Choose the mode.' }]}><Select options={modes} style={{ width: 160 }} /></Form.Item>
      <Form.Item name="bankAccountId" label="Pay from" rules={[{ required: true, message: 'Choose the account to pay from.' }]}>
        <Select options={payFrom} style={{ width: 280 }} notFoundContent={mode === 'Cash' ? 'No cash account.' : 'No bank account.'} />
      </Form.Item>
      {mode !== 'Cash' && (
        <Form.Item name="instrumentNo" label={cheque ? 'Cheque no.' : 'Reference'} rules={cheque ? [{ required: true, whitespace: true, message: 'Enter the cheque number.' }] : []}>
          <Input maxLength={50} style={{ width: 180 }} />
        </Form.Item>
      )}
      {cheque && (
        <Form.Item name="instrumentDate" label="Cheque date" rules={[{ required: true, message: 'Enter the cheque date.' }]}>
          <DatePicker />
        </Form.Item>
      )}
    </div>
  );
}

/** Branch, supplier, date, mode, pay-from account, instrument, *Paying* and note. */
export function PaymentHeaderFields(props: HeaderProps) {
  return (
    <div className="flex flex-col">
      <FirstRow {...props} />
      <SecondRow {...props} />
      <div className="flex flex-wrap gap-x-3">
        <Form.Item name="paidAmount" label="Paying ₹" extra="Empty = the sum of the allocations; more than that is an advance.">
          <InputNumber min={0} step={0.01} precision={2} style={{ width: 200 }} />
        </Form.Item>
        <Form.Item name="note" label="Note"><Input.TextArea rows={1} maxLength={500} style={{ width: 360 }} /></Form.Item>
      </div>
    </div>
  );
}
