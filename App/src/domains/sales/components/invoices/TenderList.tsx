import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, InputNumber, Select } from 'antd';
import type { FormInstance, FormListFieldData } from 'antd';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { accountOptions, useBranchAccounts } from '../../hooks/useBranchAccounts';
import { TENDER_LABELS, isMoneyMode, type SalesInvoicePreviewOldGold, type SalesOpenAdvance, type TenderMode } from '../../models/invoiceModels';
import { ADVANCE_MODES, formatMoney, formatWeight, type AdvanceMode, type SalesBankAccount } from '../../models/salesModels';
import { salesInvoiceService } from '../../services/invoiceService';
import type { CustomerMode, InvoiceForm, TenderForm } from './invoiceForm';

/** What the tender rows need from the invoice: the branch's accounts, the customer's open advances and the modes allowed. */
interface TenderContext {
  readonly accounts: readonly SalesBankAccount[];
  readonly accountsLoading: boolean;
  readonly advances: readonly SalesOpenAdvance[];
  readonly advancesLoading: boolean;
  readonly modes: readonly TenderMode[];
}

interface TenderRowProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly field: FormListFieldData;
  readonly context: TenderContext;
  readonly onRemove: (() => void) | null;
}

const advanceLabel = (a: SalesOpenAdvance) =>
  `${a.kind === 'CreditNote' ? 'Credit note ' : ''}${a.number}${a.date ? ` · ${formatAccountingDate(a.date)}` : ''} · open ${formatMoney(a.openAmount)} of ${formatMoney(a.amount)}${a.orderNumber ? ` · ${a.orderNumber}` : ''}`;

/** The third field of a row: the bank / cash account of a money tender, the AR advance adjusted, or the credit note. */
function TenderTarget({ field, mode, context }: { readonly field: FormListFieldData; readonly mode: TenderMode | null | undefined; readonly context: TenderContext }) {
  if (mode === 'Advance') {
    return (
      <Form.Item name={[field.name, 'advanceNumber']} label="Advance receipt / credit note" rules={[{ required: true, message: 'Choose the advance or credit note.' }]}>
        <Select loading={context.advancesLoading} options={context.advances.map((a) => ({ value: a.number, label: advanceLabel(a) }))}
          notFoundContent="The customer has no open advance or credit note." />
      </Form.Item>
    );
  }
  if (mode === 'Credit') return <div className="mt-7 text-ink-muted">Due after the customer&apos;s credit days; it stays open in receivables.</div>;
  return (
    <Form.Item name={[field.name, 'bankAccountId']} label={mode === 'Cash' ? 'Cash account' : 'Bank account'} rules={[{ required: true, message: 'Choose the account.' }]}>
      <Select loading={context.accountsLoading} disabled={!mode} options={accountOptions(context.accounts, mode as AdvanceMode | null | undefined)}
        notFoundContent="No account of this kind for the branch." />
    </Form.Item>
  );
}

/** One payment: mode, amount, then the account (money), the advance (adjustment) or nothing (credit), and a reference. */
function TenderRow({ form, field, context, onRemove }: TenderRowProps) {
  const mode = Form.useWatch(['tenders', field.name, 'mode'], form) as TenderMode | null | undefined;
  const reset = () => form.setFieldValue(['tenders', field.name], { ...(form.getFieldValue(['tenders', field.name]) as TenderForm), bankAccountId: null, advanceNumber: null });
  return (
    <div className="grid grid-cols-1 items-start gap-x-3 md:grid-cols-[170px_160px_1fr_1fr_40px]">
      <Form.Item name={[field.name, 'mode']} label="Mode" rules={[{ required: true, message: 'Choose the mode.' }]}>
        <Select options={context.modes.map((m) => ({ value: m, label: TENDER_LABELS[m] }))} onChange={reset} />
      </Form.Item>
      <Form.Item name={[field.name, 'amount']} label="Amount ₹" rules={[{ required: true, message: 'Enter the amount.' }]}>
        <InputNumber min={0.01} precision={2} className="w-full" />
      </Form.Item>
      <TenderTarget field={field} mode={mode} context={context} />
      <Form.Item name={[field.name, 'reference']} label="Reference">
        <Input maxLength={60} placeholder={isMoneyMode(mode) ? 'UTR, card slip, cheque no.' : 'Note'} />
      </Form.Item>
      {onRemove ? <Button type="text" danger className="mt-7" icon={<DeleteOutlined />} aria-label="Remove payment" onClick={onRemove} /> : <span />}
    </div>
  );
}

/** C14b: the OldGold tender computed by the server from the Old gold block (read-only). */
function OldGoldTenderRow({ oldGold }: { readonly oldGold: SalesInvoicePreviewOldGold }) {
  return (
    <div className="mb-3 grid grid-cols-1 gap-x-3 md:grid-cols-[170px_160px_1fr]">
      <span><span className="text-ink-muted">Mode</span><br />{TENDER_LABELS.OldGold}</span>
      <span><span className="text-ink-muted">Amount ₹</span><br />{formatMoney(oldGold.amount)}</span>
      <span className="text-ink-muted">{formatWeight(oldGold.fineWeight)} fine {oldGold.metalCode} from the customer&apos;s balance (set in the Old gold block)</span>
    </div>
  );
}

/** "Tendered ₹X of ₹Y": what the counter has entered (and the old gold applied) against the server's total (posting needs them equal). */
function TenderedText({ form, total, oldGold }: { readonly form: FormInstance<InvoiceForm>; readonly total: number | null; readonly oldGold: number }) {
  const tenders = (Form.useWatch('tenders', form) as readonly TenderForm[] | undefined) ?? [];
  const entered = tenders.reduce((sum, t) => sum + (t.amount ?? 0), oldGold);
  if (total === null) return null;
  const done = Math.round(entered * 100) === Math.round(total * 100);
  return <span className={done ? 'text-ink-muted' : 'text-red-600'}>Tendered {formatMoney(entered)} of {formatMoney(total)}</span>;
}

/** The server's limit of tenders per invoice (SalesInvoice.MaxTenders). */
const MAX_TENDERS = 10;

/** Accounts of the branch; for a named customer the open advances and (with sales.invoice.credit) credit. */
function useTenderContext(form: FormInstance<InvoiceForm>, canCredit: boolean): TenderContext {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const named = (Form.useWatch('customerMode', { form, preserve: true }) as CustomerMode | undefined) === 'customer';
  const chosen = Form.useWatch('customerId', { form, preserve: true }) as string | null | undefined;
  const customerId = named ? chosen : null;
  const { accounts, loading } = useBranchAccounts(unitId);
  const advances = useAsyncData((signal) => (customerId && unitId ? salesInvoiceService.openAdvances(customerId, unitId, signal) : Promise.resolve([])), [customerId, unitId]);
  const modes: TenderMode[] = [...ADVANCE_MODES, ...(customerId ? ['Advance' as const] : []), ...(customerId && canCredit ? ['Credit' as const] : [])];
  return { accounts, accountsLoading: loading, advances: advances.state.data ?? [], advancesLoading: advances.state.phase === 'loading', modes };
}

interface TenderListProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly total: number | null;
  readonly canCredit: boolean;
  /** C14b: the old gold applied (preview), shown as a read-only tender. */
  readonly oldGold: SalesInvoicePreviewOldGold | null;
}

/** Payment of the invoice: one or more tenders (Split payment); posting needs them to add up to the invoice total. */
export function TenderList({ form, total, canCredit, oldGold }: TenderListProps) {
  const context = useTenderContext(form, canCredit);
  return (
    <Form.List name="tenders">
      {(fields, { add, remove }) => (
        <div className="flex flex-col">
          {oldGold && <OldGoldTenderRow oldGold={oldGold} />}
          {fields.map((field) => (
            <TenderRow key={field.key} form={form} field={field} context={context} onRemove={fields.length > 1 ? () => remove(field.name) : null} />
          ))}
          <div className="flex flex-wrap items-center gap-3">
            <Button icon={<PlusOutlined />} onClick={() => add({ mode: 'Upi' })} disabled={fields.length >= MAX_TENDERS}>Split payment</Button>
            <TenderedText form={form} total={total} oldGold={oldGold?.amount ?? 0} />
          </div>
        </div>
      )}
    </Form.List>
  );
}
