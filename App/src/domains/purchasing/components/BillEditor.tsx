import { Alert, Button, Form, Popconfirm, Space, Spin, Typography } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { OwnerAttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { useBillActions } from '../hooks/useBillActions';
import { useBillPreview, type PreviewState } from '../hooks/useBillPreview';
import { BILL_ATTACHMENT_OWNER, PurchasingPermissions, formatMoney, type BillFormOptions, type LocationOption, type SupplierBill } from '../models/purchasingModels';
import { BillHeaderFields, BoardRateHints } from './BillHeaderFields';
import { BillLineGrid } from './BillLineGrid';
import type { BillForm, LineForm } from './billInput';

interface EditorProps {
  readonly form: FormInstance<BillForm>;
  readonly bill: SupplierBill | null;
  readonly options: BillFormOptions;
  readonly locations: readonly LocationOption[];
  readonly onSaved: (bill: SupplierBill) => void;
  readonly onClose: () => void;
}

/** "Use board rate": the preview's amount is copied into the line, which stays editable afterwards. */
function useBoardRateAmounts(form: FormInstance<BillForm>, preview: PreviewState) {
  useEffect(() => {
    if (!preview.preview) return;
    preview.indexes.forEach((row, i) => {
      const line = form.getFieldValue(['lines', row]) as LineForm | undefined;
      const computed = preview.preview?.lines[i];
      if (line?.useBoardRate && computed) form.setFieldValue(['lines', row], { ...line, amount: computed.amount, useBoardRate: false });
    });
  }, [form, preview]);
}

/** Scanned bill (Document service, owner purchasing.bill): after the draft is saved; required before posting when the setting says so. */
function ScannedBill({ bill, required }: { readonly bill: SupplierBill | null; readonly required: boolean }) {
  const canCreate = usePermissions().has(PurchasingPermissions.create);
  const title = required ? 'Scanned bill (required before posting)' : 'Scanned bill';
  if (!bill) return <Typography.Text type="secondary">{title}: save the draft first, then attach the supplier's PDF or image.</Typography.Text>;
  return <OwnerAttachmentsPanel ownerType={BILL_ATTACHMENT_OWNER} ownerId={bill.id} title={title} attachable={canCreate} removable={canCreate} />;
}

/** Bill total ₹… (GST 3 %: ₹…), from the server preview; Cancel, Save draft and Post bill. */
function Footer({ form, bill, preview, onSaved, onClose }: Pick<EditorProps, 'form' | 'bill' | 'onSaved' | 'onClose'> & { readonly preview: PreviewState }) {
  const { has } = usePermissions();
  const { save, post, cancel, busy } = useBillActions(form, bill, onSaved);
  const p = preview.preview;
  const total = p ? `Bill total ${formatMoney(p.totalAmount)} (GST ${p.gstLabel}: ${formatMoney(p.taxAmount)})` : 'Bill total —';
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line pt-4">
      <span className="flex items-center gap-2 text-base font-semibold tabular-nums">{total}{preview.loading && <Spin size="small" />}</span>
      <Space wrap>
        <Button onClick={onClose}>Cancel</Button>
        {bill && <Popconfirm title={`Cancel draft ${bill.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel bill</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {has(PurchasingPermissions.post) && <Button type="primary" onClick={() => void post()} loading={busy}>Post bill</Button>}
      </Space>
    </div>
  );
}

/** The New supplier bill drawer as the client screen (Phase4_C5_Task_Plan.md §2.8): header, lines, scanned bill and totals. */
export function BillEditor({ form, bill, options, locations, onSaved, onClose }: EditorProps) {
  const unitId = Form.useWatch<string | null | undefined>('unitId', form) ?? null;
  const billDate = Form.useWatch<BillForm['billDate']>('billDate', form);
  const preview = useBillPreview(form, true);
  useBoardRateAmounts(form, preview);
  const canOverrideTax = usePermissions().has(PurchasingPermissions.overrideTax) && options.canOverrideTax;
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      {bill?.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${bill.rejectionReason}`} />}
      <BillHeaderFields options={options} bill={bill} unitId={unitId} canOverrideTax={canOverrideTax} preview={preview} locations={locations} />
      <ScannedBill bill={bill} required={options.attachmentRequired} />
      <BoardRateHints hints={preview.preview?.boardRates ?? []} billDate={billDate ? billDate.format('YYYY-MM-DD') : null} />
      <BillLineGrid form={form} options={options} preview={preview} />
      {preview.error && <Alert type="warning" showIcon message={preview.error} />}
      <Footer form={form} bill={bill} preview={preview} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
