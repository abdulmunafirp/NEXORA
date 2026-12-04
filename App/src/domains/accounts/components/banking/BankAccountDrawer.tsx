import { Button, DatePicker, Drawer, Form, Input, Popconfirm, Select, Table, Tabs, Typography } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { LoadError } from '@/shared/components/LoadError';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { formatAmount } from '../../models/amountFormat';
import { BankLimits, type BankAccount, type BankAccountKind, type BankAccountRequest, type BankTransaction } from '../../models/bankModels';
import { bankAccountService } from '../../services/bankAccountService';
import { BANK_TRANSACTION_COLUMNS } from './bankColumns';

interface BankAccountDrawerProps {
  /** The account to open, or null for a new one. */
  readonly account: BankAccount | null;
  readonly canChange: boolean;
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

function toRequest(values: BankAccountRequest): BankAccountRequest {
  const clean = (v: string | null | undefined) => (v && v.trim() ? v.trim() : null);
  return { ...values, bankName: clean(values.bankName), branchName: clean(values.branchName), accountNumber: clean(values.accountNumber), routingCode: clean(values.routingCode) };
}

/** Kind, Bank / Cash control ledger account (one bank account each), bank details (CashAndBank.md §1.1). */
function BankAccountForm({ account, canChange, onSaved }: { readonly account: BankAccount | null; readonly canChange: boolean; readonly onSaved: () => void }) {
  const [form] = Form.useForm<BankAccountRequest>();
  const { has } = usePermissions();
  const ledgers = useAsyncData((signal) => bankAccountService.ledgerAccounts(signal), []);
  const { run, busy } = useAction();
  const kind = Form.useWatch<BankAccountKind | undefined>('kind', form) ?? 'Bank';
  const editable = canChange && has(AccountsPermissions.bankConfigure);
  useEffect(() => form.setFieldsValue(account ? { ...account, accountNumber: account.accountNumberMasked } : { kind: 'Bank' }), [form, account]);
  const reveal = () => account && void run(() => bankAccountService.accountNumber(account.id)).then((r) => r && form.setFieldValue('accountNumber', r.accountNumber));
  const save = (values: BankAccountRequest) => void run(() => (account ? bankAccountService.update(account.id, toRequest(values), account.rowVersion) : bankAccountService.create(toRequest(values))),
    { success: 'Bank account saved.', onError: (e) => applyFieldErrors(form, e) }).then((saved) => saved && onSaved());
  const options = (ledgers.state.data ?? []).filter((a) => a.controlKind === kind).map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }));
  return (
    <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
      <Form.Item name="kind" label="Kind" rules={[{ required: true }]}><Select disabled={account?.isUsed ?? false} options={[{ value: 'Bank', label: 'Bank' }, { value: 'Cash', label: 'Cash' }]} /></Form.Item>
      <Form.Item name="ledgerAccountId" label="Ledger account" rules={[{ required: true, message: 'Choose the ledger account.' }]} extra={`Only ${kind.toLowerCase()} control accounts; fixed once the account is used on a voucher.`}>
        <Select showSearch optionFilterProp="label" disabled={account?.isUsed ?? false} options={options} notFoundContent={`No ${kind.toLowerCase()} control account in the chart`} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={BankLimits.name} /></Form.Item>
      {kind === 'Bank' && <BankDetailFields showReveal={!!account?.accountNumberMasked && editable} onReveal={reveal} />}
      {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
    </Form>
  );
}

function BankDetailFields({ showReveal, onReveal }: { readonly showReveal: boolean; readonly onReveal: () => void }) {
  return (
    <>
      <Form.Item name="bankName" label="Bank"><Input maxLength={BankLimits.name} /></Form.Item>
      <Form.Item name="branchName" label="Bank branch"><Input maxLength={BankLimits.name} /></Form.Item>
      <Form.Item name="accountNumber" label="Account number" extra={showReveal ? <Button size="small" type="link" className="p-0!" onClick={onReveal}>Show full number to edit it</Button> : null}>
        <Input maxLength={BankLimits.accountNumber} autoComplete="off" />
      </Form.Item>
      <Form.Item name="routingCode" label="IFSC / SWIFT / sort code"><Input maxLength={BankLimits.routingCode} /></Form.Item>
    </>
  );
}

/** GL rows of the account's ledger account with the running balance (CashAndBank.md §1.2). */
function TransactionsTab({ account }: { readonly account: BankAccount }) {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().startOf('year'), dayjs()]);
  const { state, reload } = useAsyncData((signal) => bankAccountService.transactions(account.id, range[0].format('YYYY-MM-DD'), range[1].format('YYYY-MM-DD'), signal), [account.id, range]);
  return (
    <div className="flex flex-col gap-3">
      <DatePicker.RangePicker value={range} format={datePattern()} allowClear={false} onChange={(v) => v?.[0] && v[1] && setRange([v[0], v[1]])} />
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      {state.data && <Typography.Text>Opening balance: <b>{formatAmount(state.data.openingBalance)}</b> · Closing balance: <b>{formatAmount(state.data.closingBalance)}</b></Typography.Text>}
      <Table<BankTransaction> rowKey={(t) => t.glEntryId} size="small" pagination={false} loading={state.phase === 'loading'} columns={BANK_TRANSACTION_COLUMNS}
        dataSource={[...(state.data?.lines ?? [])]} scroll={{ x: 840, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No postings in the period.' }} />
    </div>
  );
}

function StatusAction({ account, onSaved }: { readonly account: BankAccount; readonly onSaved: () => void }) {
  const { run, busy } = useAction();
  const action = account.active ? 'deactivate' : 'reactivate';
  return (
    <Popconfirm title={account.active ? 'Deactivate? It can no longer be chosen on vouchers.' : 'Reactivate this account?'}
      onConfirm={() => void run(() => bankAccountService.setStatus(account, action), { success: 'Status changed.' }).then((r) => r && onSaved())}>
      <Button danger={account.active} loading={busy}>{account.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

/** Create a bank / cash account, or view / edit one with its transactions. */
export function BankAccountDrawer({ account, canChange, onClose, onSaved }: BankAccountDrawerProps) {
  const size = useDrawerSize(720);
  const { has } = usePermissions();
  const extra = account && canChange && has(AccountsPermissions.bankConfigure) ? <StatusAction account={account} onSaved={onSaved} /> : null;
  const form = <BankAccountForm account={account} canChange={canChange} onSaved={onSaved} />;
  return (
    <Drawer open title={account ? account.name : 'New bank or cash account'} onClose={onClose} size={size} destroyOnHidden extra={extra}>
      {account ? <Tabs items={[{ key: 'details', label: 'Details', children: form }, { key: 'transactions', label: 'Transactions', children: <TransactionsTab account={account} /> }]} /> : form}
    </Drawer>
  );
}
