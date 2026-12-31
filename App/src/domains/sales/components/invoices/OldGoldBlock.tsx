import { Alert, Button, Form, InputNumber, Select, Typography } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect, useRef } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { SalesInvoicePreview, SalesInvoicePreviewOldGold, SalesOldGoldBalance } from '../../models/invoiceModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import { salesInvoiceService } from '../../services/invoiceService';
import type { CustomerMode, InvoiceForm } from './invoiceForm';

interface BlockProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly preview: SalesInvoicePreview | null;
  /** Invoice order: pre-fill the fine credited on the order's linked receipts (new invoices only). */
  readonly prefillOrderId: string | null;
}

const round3 = (value: number) => Math.round(value * 1000) / 1000;

/** The most fine weight that can be applied: the open balance, capped at the fine weight of the invoice's items of the metal. */
const oldGoldCap = (balance: SalesOldGoldBalance, preview: SalesInvoicePreview | null) => {
  const items = preview?.metalFines?.find((m) => m.metalId === balance.metalId)?.fineWeight ?? 0;
  return round3(Math.min(balance.fineWeight, items));
};

/** The named customer's open balances at the invoice's branch (none for a walk-in). */
function useBalances(form: FormInstance<InvoiceForm>, orderId: string | null) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const named = (Form.useWatch('customerMode', { form, preserve: true }) as CustomerMode | undefined) === 'customer';
  const chosen = Form.useWatch('customerId', { form, preserve: true }) as string | null | undefined;
  const customerId = named ? chosen : null;
  const { state } = useAsyncData(
    (signal) => (customerId && unitId ? salesInvoiceService.oldGoldBalance(customerId, unitId, orderId, signal) : Promise.resolve([])), [customerId, unitId, orderId]);
  return { balances: state.data ?? [], loading: state.phase === 'loading', named };
}

/** Invoice order: once, the fine credited on the order's receipts (capped at the balance and the items' fine) is applied. */
function usePrefill(form: FormInstance<InvoiceForm>, balances: readonly SalesOldGoldBalance[], preview: SalesInvoicePreview | null, enabled: boolean) {
  const done = useRef(false);
  useEffect(() => {
    if (!enabled || done.current || !preview) return;
    const linked = balances.find((b) => b.linkedFine > 0);
    if (!linked) return;
    done.current = true;
    const fine = round3(Math.min(linked.linkedFine, oldGoldCap(linked, preview)));
    if (fine > 0 && !form.getFieldValue('oldGoldFine')) form.setFieldsValue({ oldGoldMetalId: linked.metalId, oldGoldFine: fine });
  }, [enabled, balances, preview, form]);
}

/** Covered / uncovered weight per line and the OldGold tender (carried value and gain / loss only with inventory.cost.view). */
function AppliedSummary({ preview, applied }: { readonly preview: SalesInvoicePreview; readonly applied: SalesInvoicePreviewOldGold }) {
  const covered = preview.lines.filter((l) => (l.oldGoldCoveredNet ?? 0) > 0);
  return (
    <div className="flex flex-col gap-1 text-sm">
      {covered.map((l) => (
        <span key={l.lineNo}>
          Line {l.lineNo}{l.tagNo ? ` (${l.tagNo})` : ''}: old gold covers {formatWeight(l.oldGoldCoveredNet)} of {formatWeight(l.netWeight)} net ={' '}
          {formatMoney(l.oldGoldCoveredValue)} of the metal value {formatMoney(l.metalValue)}; the rest is paid in money
        </span>
      ))}
      <b>Old gold tender {formatMoney(applied.amount)} for {formatWeight(applied.fineWeight)} fine {applied.metalCode}</b>
      {applied.carriedReleased !== null && (
        <span className="text-ink-muted">
          Carried value released {formatMoney(applied.carriedReleased)} · {(applied.gainLoss ?? 0) >= 0 ? 'gain' : 'loss'} {formatMoney(Math.abs(applied.gainLoss ?? 0))}
        </span>
      )}
    </div>
  );
}

/** Metal and fine weight to apply; "Apply all" fills the most that can be applied. */
function ApplyFields({ form, balances, preview }: { readonly form: FormInstance<InvoiceForm>; readonly balances: readonly SalesOldGoldBalance[]; readonly preview: SalesInvoicePreview | null }) {
  const metalId = Form.useWatch('oldGoldMetalId', form) as string | null | undefined;
  const balance = balances.find((b) => b.metalId === metalId) ?? null;
  const cap = balance ? oldGoldCap(balance, preview) : 0;
  const label = (b: SalesOldGoldBalance) => `${b.metalCode} · ${formatWeight(b.fineWeight)} fine open${b.carriedValue !== null ? ` · carried ${formatMoney(b.carriedValue)}` : ''}`;
  return (
    <div className="grid grid-cols-1 items-start gap-x-3 md:grid-cols-[1fr_180px_auto]">
      <Form.Item name="oldGoldMetalId" label="Balance">
        <Select allowClear options={balances.map((b) => ({ value: b.metalId, label: label(b) }))} onChange={() => form.setFieldValue('oldGoldFine', null)} />
      </Form.Item>
      <Form.Item name="oldGoldFine" label="Fine weight to apply (g)" extra={balance ? `At most ${formatWeight(cap)}` : undefined}>
        <InputNumber min={0.001} precision={3} className="w-full" disabled={!balance} />
      </Form.Item>
      <Button className="mt-7" disabled={!balance || cap <= 0} onClick={() => form.setFieldValue('oldGoldFine', cap)}>Apply all</Button>
    </div>
  );
}

/**
 * C14b (OldGoldExchange.md §2, §5): the Old gold block of the invoice drawer – the customer's open balance per metal at the branch, the fine
 * weight to apply and, from the server preview, the covered / uncovered weight per line and the OldGold tender. Named customers only.
 */
export function OldGoldBlock({ form, preview, prefillOrderId }: BlockProps) {
  const { balances, loading, named } = useBalances(form, prefillOrderId);
  usePrefill(form, balances, preview, prefillOrderId !== null);
  if (!named || (!loading && balances.length === 0 && !form.getFieldValue('oldGoldMetalId'))) return null;
  return (
    <div className="rounded-lg border border-line p-4">
      <Typography.Text strong>Old gold</Typography.Text>
      <Typography.Paragraph type="secondary" className="mb-2!">
        The customer&apos;s old-gold credit covers the metal weight of the items; value addition, making, stones, hallmarking and GST are paid in money.
      </Typography.Paragraph>
      <ApplyFields form={form} balances={balances} preview={preview} />
      {preview?.oldGold ? <AppliedSummary preview={preview} applied={preview.oldGold} /> : null}
      {!loading && balances.length === 0 && <Alert type="info" showIcon message="The customer has no open old-gold balance at this branch." />}
    </div>
  );
}
