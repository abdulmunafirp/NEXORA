import { Alert, DatePicker, Input, InputNumber, Select, Typography } from 'antd';
import dayjs from 'dayjs';
import type { ReactNode } from 'react';
import { datePattern } from '@/shared/formatting/dateFormat';
import type { VoucherEditor } from '../../hooks/useVoucherEditor';
import type { BankAccountOption } from '../../models/bankModels';
import { JournalLimits, type PostableAccount } from '../../models/journalModels';
import type { PartyOption } from '../../models/partyModels';
import { VoucherLimits, type VoucherType } from '../../models/voucherModels';

interface VoucherHeaderFieldsProps {
  readonly type: VoucherType;
  readonly editor: VoucherEditor;
  readonly bankAccounts: readonly BankAccountOption[];
  readonly parties: readonly PartyOption[];
  /** Postable accounts of the form; the party's control account must be one of them to be filled in. */
  readonly accounts: readonly PostableAccount[];
}

function Field({ label, children }: { readonly label: string; readonly children: ReactNode }) {
  return <label className="flex flex-col gap-1"><Typography.Text strong>{label}</Typography.Text>{children}</label>;
}

const bankOptions = (accounts: readonly BankAccountOption[]) => accounts.map((a) => ({ value: a.id, label: `${a.name} (${a.kind})` }));

/**
 * Contra: from, to and amount; receipts and payments: bank / cash account, party or payee (VoucherManagement.md §1.1).
 * Choosing the party fills its default receivable (receipt) / payable (payment) account on a line.
 */
function MoneyFields({ type, editor, bankAccounts, parties, accounts }: VoucherHeaderFieldsProps) {
  const { header, setHeader } = editor;
  if (type === 'Contra') {
    return (
      <>
        <Field label="From"><Select value={header.bankAccountId} options={bankOptions(bankAccounts)} placeholder="Bank or cash account" onChange={(v: string) => setHeader({ bankAccountId: v })} /></Field>
        <Field label="To"><Select value={header.counterBankAccountId} options={bankOptions(bankAccounts.filter((a) => a.id !== header.bankAccountId))} placeholder="Bank or cash account" onChange={(v: string) => setHeader({ counterBankAccountId: v })} /></Field>
        <Field label="Amount"><InputNumber min={0} max={JournalLimits.maxAmount} controls={false} className="w-full" value={header.amount} onChange={(v) => setHeader({ amount: v ?? null })} /></Field>
      </>
    );
  }
  return (
    <>
      <Field label={type === 'Receipt' ? 'Received into' : 'Paid from'}>
        <Select value={header.bankAccountId} options={bankOptions(bankAccounts)} placeholder="Bank or cash account" onChange={(v: string) => setHeader({ bankAccountId: v })} />
      </Field>
      <Field label={type === 'Receipt' ? 'Received from (party)' : 'Paid to (party)'}>
        <Select allowClear showSearch optionFilterProp="label" value={header.partyId} options={parties.map((p) => ({ value: p.id, label: `${p.code} ${p.name}` }))}
          placeholder="Customer or supplier (optional)" status={editor.partyNotice ? 'warning' : ''}
          onChange={(v: string | undefined) => editor.selectParty(parties.find((p) => p.id === v) ?? null, accounts)} />
      </Field>
      {!header.partyId && <Field label={type === 'Receipt' ? 'Payer' : 'Payee'}><Input value={header.payee} maxLength={VoucherLimits.payee} onChange={(e) => setHeader({ payee: e.target.value })} /></Field>}
    </>
  );
}

/** The voucher header above the line grid; date, branch and narration use the journal header fields. */
export function VoucherHeaderFields(props: VoucherHeaderFieldsProps) {
  const { header, setHeader } = props.editor;
  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
      <MoneyFields {...props} />
      <Field label="Instrument no. (cheque / transfer)"><Input value={header.instrumentNo} maxLength={VoucherLimits.instrument} onChange={(e) => setHeader({ instrumentNo: e.target.value })} /></Field>
      <Field label="Instrument date">
        <DatePicker value={header.instrumentDate ? dayjs(header.instrumentDate) : null} format={datePattern()} onChange={(d) => setHeader({ instrumentDate: d ? d.format('YYYY-MM-DD') : null })} />
      </Field>
      {props.type !== 'Contra' && props.editor.partyNotice && <Alert type="warning" showIcon className="md:col-span-3" message={props.editor.partyNotice} role="alert" />}
    </div>
  );
}
