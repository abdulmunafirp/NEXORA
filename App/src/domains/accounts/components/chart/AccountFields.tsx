import { Form, Input, InputNumber, Select, Switch, Typography } from 'antd';
import {
  CASH_FLOW_CATEGORIES,
  CHART_CODE_PATTERN,
  ChartLimits,
  CONTROL_KINDS,
  type AccountGroup,
  type AccountType,
  type StatementClassification,
} from '../../models/chartModels';

interface AccountFieldsProps {
  readonly type: AccountType;
  readonly groups: readonly AccountGroup[];
  readonly classifications: readonly StatementClassification[];
}

/** Group (same type only), code, name and notes. */
export function AccountIdentityFields({ type, groups }: Omit<AccountFieldsProps, 'classifications'>) {
  const options = groups.filter((g) => g.accountTypeCode === type.code && g.active).map((g) => ({ value: g.id, label: `${g.code} ${g.name}` }));
  return (
    <>
      <Form.Item name="groupId" label="Group" rules={[{ required: true, message: 'Choose the group.' }]} extra={`Only active ${type.name.toLowerCase()} groups: an account keeps its type.`}>
        <Select showSearch optionFilterProp="label" options={options} />
      </Form.Item>
      <Form.Item name="code" label="Code" rules={[{ required: true, message: 'Enter a code.' }, { pattern: CHART_CODE_PATTERN, message: "1-30 letters, digits, '.', '-' or '_'." }]}
        extra="Unique in the company among groups and accounts, ignoring letter case; fixed after the first posting.">
        <Input maxLength={ChartLimits.code} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}>
        <Input maxLength={ChartLimits.name} />
      </Form.Item>
      <Form.Item name="description" label="Usage notes">
        <Input.TextArea rows={2} maxLength={ChartLimits.description} />
      </Form.Item>
    </>
  );
}

/** Normal balance (contra switch), statement classification, cash-flow category, control kind, posting and order. */
export function AccountClassificationFields({ type, classifications }: Omit<AccountFieldsProps, 'groups'>) {
  const isContra = Form.useWatch<boolean | undefined>('isContra') ?? false;
  const opposite = type.normalBalance === 'Debit' ? 'Credit' : 'Debit';
  const normal = isContra ? opposite : type.normalBalance;
  return (
    <>
      <Form.Item name="isContra" label="Contra account" valuePropName="checked" extra={<Typography.Text type="secondary">Normal balance: <b>{normal}</b>{isContra ? ' (opposite of the type, e.g. accumulated depreciation)' : ''}</Typography.Text>}>
        <Switch />
      </Form.Item>
      <Form.Item name="statementClassificationCode" label="Statement classification" rules={[{ required: true, message: 'Choose the classification.' }]}>
        <Select options={classifications.filter((c) => c.accountTypeCode === type.code).map((c) => ({ value: c.code, label: c.name }))} />
      </Form.Item>
      <Form.Item name="cashFlowCategory" label="Cash-flow category" extra="Cash and bank accounts use Cash (cash and cash equivalents). Empty = default for the type.">
        <Select allowClear options={CASH_FLOW_CATEGORIES.map((c) => ({ value: c, label: c }))} />
      </Form.Item>
      <Form.Item name="controlKind" label="Control account" extra="Marks a cash, bank, receivable or payable control account. Manual journals to it show a warning until sub-ledgers exist.">
        <Select allowClear options={CONTROL_KINDS.map((k) => ({ value: k, label: k }))} />
      </Form.Item>
      <Form.Item name="isPostingAllowed" label="Posting allowed" valuePropName="checked">
        <Switch />
      </Form.Item>
      <Form.Item name="sortOrder" label="Display order" rules={[{ required: true }]}>
        <InputNumber min={0} max={100000} className="w-full" />
      </Form.Item>
      <AccountFlagFields type={type} />
    </>
  );
}

/** The two company-wide flags: offered on Equity (and Liability for the opening difference) accounts only. */
function AccountFlagFields({ type }: { readonly type: AccountType }) {
  if (type.code !== 'EQUITY' && type.code !== 'LIABILITY') return null;
  return (
    <>
      <Form.Item name="isOpeningDifference" label="Opening balance difference" valuePropName="checked"
        extra="Receives the difference when the opening balances do not balance. One account per company; it needs no control kind and cannot lose the flag while it has a balance.">
        <Switch />
      </Form.Item>
      {type.code === 'EQUITY' && (
        <Form.Item name="isRetainedEarnings" label="Retained earnings" valuePropName="checked" extra="Receives the year-end result when a financial year is closed. One account per company.">
          <Switch />
        </Form.Item>
      )}
    </>
  );
}
