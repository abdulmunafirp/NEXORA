import { Collapse, DatePicker, Form, Input, InputNumber, Select, Typography } from 'antd';
import dayjs from 'dayjs';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { PreviewState } from '../hooks/useBillPreview';
import { formatMoney, type BillFormOptions, type BoardRateHint, type LocationOption, type SupplierBill } from '../models/purchasingModels';
import { SupplierSelect } from './SupplierSelect';

interface HeaderProps {
  readonly options: BillFormOptions;
  readonly bill: SupplierBill | null;
  readonly unitId: string | null;
  readonly canOverrideTax: boolean;
  readonly preview: PreviewState;
}

/** Row 1 as on the client screen: branch, supplier / karigar, supplier bill no., bill date (not in the future). */
function FirstRow({ options, bill, unitId }: Omit<HeaderProps, 'canOverrideTax' | 'preview'>) {
  const branches = options.branches.map((b) => ({ value: b.id, label: `${b.code} — ${b.name}` }));
  const current = bill ? { id: bill.partyId, name: bill.partyName, code: bill.partyCode } : null;
  const today = dayjs(options.today);
  return (
    <div className="flex flex-wrap gap-x-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}><Select options={branches} disabled={bill !== null} style={{ width: 220 }} /></Form.Item>
      <Form.Item name="partyId" label="Supplier / karigar" rules={[{ required: true, message: 'Choose the supplier or karigar.' }]}><SupplierSelect unitId={unitId} current={current} /></Form.Item>
      <Form.Item name="supplierBillNo" label="Supplier bill no." rules={[{ required: true, whitespace: true, message: "Enter the supplier's bill number." }]}>
        <Input maxLength={40} style={{ width: 180 }} />
      </Form.Item>
      <Form.Item name="billDate" label="Bill date" rules={[{ required: true, message: 'Enter the bill date.' }]}>
        <DatePicker disabledDate={(d) => d.isAfter(today, 'day')} allowClear={false} />
      </Form.Item>
    </div>
  );
}

/** GST % of the bill: the category default (preview label) unless a user with the override permission picks one code. */
function GstField({ options, canOverrideTax, preview }: Pick<HeaderProps, 'options' | 'canOverrideTax' | 'preview'>) {
  const codes = options.taxCodes.map((t) => ({ value: t.id, label: `${t.code}${t.ratePercent !== null ? ` — ${t.ratePercent} %` : ''}` }));
  const shown = preview.preview?.taxPending ? 'After choosing the supplier' : preview.preview?.gstLabel;
  return (
    <Form.Item name="taxCodeId" label="GST %" extra="Default by category — confirm with accountant">
      <Select allowClear options={codes} disabled={!canOverrideTax} placeholder={shown ?? 'Default by category'} style={{ width: 240 }} />
    </Form.Item>
  );
}

/** Receiving location, due date, round-off and note (collapsed: most bills keep the defaults). */
function MoreFields({ options, locations, preview }: { readonly options: BillFormOptions; readonly locations: readonly LocationOption[]; readonly preview: PreviewState }) {
  const places = locations.map((l) => ({ value: l.id, label: `${l.code} — ${l.name} (${l.warehouseName})` }));
  const due = preview.preview?.dueDate ? `Default ${formatAccountingDate(preview.preview.dueDate)}` : 'Bill date + credit days';
  const children = (
    <div className="flex flex-wrap gap-x-3">
      <Form.Item name="locationId" label="Receive into" extra="Needed for metal and jewellery lines."><Select allowClear options={places} style={{ width: 280 }} /></Form.Item>
      <Form.Item name="dueDate" label="Due date"><DatePicker placeholder={due} style={{ width: 200 }} /></Form.Item>
      <Form.Item name="roundOff" label="Round-off ₹" extra={`At most ${formatMoney(options.maxRoundOff)} either way.`}>
        <InputNumber min={-options.maxRoundOff} max={options.maxRoundOff} step={0.01} precision={2} style={{ width: 150 }} />
      </Form.Item>
      <Form.Item name="note" label="Note"><Input.TextArea rows={2} maxLength={500} style={{ width: 360 }} /></Form.Item>
    </div>
  );
  return <Collapse size="small" items={[{ key: 'more', label: 'More: receive into, due date, round-off, note', children, forceRender: true }]} />;
}

/** "24K board rate 19 Dec 2026 ₹14,462/g" per metal of the bill, or that no rate exists for the date. */
export function BoardRateHints({ hints, billDate }: { readonly hints: readonly BoardRateHint[]; readonly billDate: string | null }) {
  if (hints.length === 0) return null;
  const text = (h: BoardRateHint) => (h.ratePerGram === null
    ? `No ${h.metalCode} board rate for ${formatAccountingDate(billDate)}`
    : `${h.purityCode ?? h.metalCode} board rate ${formatAccountingDate(h.rateDate)} ${formatMoney(h.ratePerGram)}/g`);
  return <div className="flex flex-wrap gap-4">{hints.map((h) => <Typography.Text key={h.metalId} type="secondary">{text(h)}</Typography.Text>)}</div>;
}

/** The bill's header: row 1, row 2 (GST %) and the collapsible More section. */
export function BillHeaderFields(props: HeaderProps & { readonly locations: readonly LocationOption[] }) {
  return (
    <div className="flex flex-col gap-2">
      <FirstRow options={props.options} bill={props.bill} unitId={props.unitId} />
      <GstField options={props.options} canOverrideTax={props.canOverrideTax} preview={props.preview} />
      <MoreFields options={props.options} locations={props.locations} preview={props.preview} />
    </div>
  );
}
