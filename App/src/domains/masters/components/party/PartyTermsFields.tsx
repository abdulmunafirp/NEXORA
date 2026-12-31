import { Form, InputNumber, Select, Typography } from 'antd';
import type { Rule } from 'antd/es/form';
import { ControlAccountList } from '@/domains/accounts/components/parties/PartyFormFields';
import {
  isCustomerType, isSupplierType, PAYMENT_MODE_LABEL, PartyMasterLimits, type ControlAccountOption, type PartyType, type PaymentMode,
} from '../../models/partyMasterModels';
import { DisabledArea } from './DisabledArea';

const PAYMENT_MODE_OPTIONS = (Object.keys(PAYMENT_MODE_LABEL) as PaymentMode[]).map((m) => ({ value: m, label: PAYMENT_MODE_LABEL[m] }));

/** Early-payment discount: percent and days are given together or not at all (PartyMaster.md §1.4). */
function bothOrNeither(other: 'earlyDiscountPercent' | 'earlyDiscountDays', message: string): Rule {
  return ({ getFieldValue }) => ({
    validator: async (_rule: unknown, value: number | null | undefined) => {
      const otherValue: unknown = getFieldValue(['terms', other]);
      const missing = value === null || value === undefined;
      if (missing && otherValue !== null && otherValue !== undefined) throw new Error(message);
    },
  });
}

/** Credit days and limit, default payment mode and early-payment discount. */
function TermsFields() {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-2">
      <Form.Item name={['terms', 'creditDays']} label="Credit days" extra="Default due date: document date + credit days." rules={[{ required: true, message: 'Enter the credit days.' }]}>
        <InputNumber min={0} max={PartyMasterLimits.maxCreditDays} precision={0} className="w-full" />
      </Form.Item>
      <Form.Item name={['terms', 'creditLimit']} label="Credit limit" extra="In base currency; empty = unlimited, 0 = no credit."><InputNumber min={0} className="w-full" /></Form.Item>
      <Form.Item name={['terms', 'defaultPaymentMode']} label="Default payment mode"><Select allowClear options={PAYMENT_MODE_OPTIONS} placeholder="None" /></Form.Item>
      <div className="grid grid-cols-2 gap-x-4">
        <Form.Item name={['terms', 'earlyDiscountPercent']} label="Early discount %" dependencies={[['terms', 'earlyDiscountDays']]} rules={[bothOrNeither('earlyDiscountDays', 'Enter the discount % too.')]}>
          <InputNumber min={0} max={100} className="w-full" />
        </Form.Item>
        <Form.Item name={['terms', 'earlyDiscountDays']} label="Within days" dependencies={[['terms', 'earlyDiscountPercent']]} rules={[bothOrNeither('earlyDiscountPercent', 'Enter the days too.')]}>
          <InputNumber min={1} max={PartyMasterLimits.maxDiscountDays} precision={0} className="w-full" />
        </Form.Item>
      </div>
    </div>
  );
}

interface PartyTermsFieldsProps {
  readonly accounts: readonly ControlAccountOption[];
  /** Walk-in customers have fixed terms (no credit); only the receivable accounts change. */
  readonly walkIn: boolean;
}

/** Terms and the receivable / payable control accounts of the party's sides (PartyMaster.md §1.4). */
export function PartyTermsFields({ accounts, walkIn }: PartyTermsFieldsProps) {
  const type = Form.useWatch<PartyType | undefined>('partyType') ?? 'Customer';
  return (
    <div className="flex flex-col gap-2">
      <DisabledArea disabled={walkIn ? true : undefined}><TermsFields /></DisabledArea>
      <Typography.Title level={5}>Control accounts</Typography.Title>
      {isCustomerType(type) && <ControlAccountList kind="Receivable" accounts={accounts} />}
      {isSupplierType(type) && <ControlAccountList kind="Payable" accounts={accounts} />}
    </div>
  );
}
