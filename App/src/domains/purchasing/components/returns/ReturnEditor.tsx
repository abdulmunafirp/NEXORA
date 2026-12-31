import { Alert, Button, DatePicker, Form, Input, InputNumber, Popconfirm, Space, Spin } from 'antd';
import type { FormInstance } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useReturnActions } from '../../hooks/useReturnActions';
import { useReturnPreview, type ReturnPreviewState } from '../../hooks/useReturnPreview';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatMoney } from '../../models/purchasingModels';
import { ReturnPermissions, type PurchaseReturn, type ReturnableBill } from '../../models/returnModels';
import { ReturnLineGrid } from './ReturnLineGrid';
import type { ReturnForm } from './returnInput';

interface EditorProps {
  readonly form: FormInstance<ReturnForm>;
  readonly bill: ReturnableBill;
  readonly current: PurchaseReturn | null;
  readonly onSaved: (r: PurchaseReturn) => void;
  readonly onClose: () => void;
}

/** Against bill …, return date, reason and round-off (limited by the company setting). */
function Header({ bill }: { readonly bill: ReturnableBill }) {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item label="Against bill">
        <span><b>{bill.billNumber}</b> · {bill.partyName} ({bill.partyCode}) · {formatAccountingDate(bill.billDate)} · {formatMoney(bill.totalAmount)}</span>
      </Form.Item>
      <Form.Item name="returnDate" label="Return date" rules={[{ required: true, message: 'Enter the return date.' }]}><DatePicker className="w-full" /></Form.Item>
      <Form.Item name="roundOff" label={`Round-off (at most ±${formatMoney(bill.maxRoundOff)})`}><InputNumber step={0.01} precision={2} className="w-full" /></Form.Item>
      <Form.Item name="reason" label="Reason" className="md:col-span-3"
        rules={[{ required: true, min: 3, max: 500, message: 'Give the reason of the return (3 to 500 characters).' }]}>
        <Input.TextArea rows={2} maxLength={500} placeholder="e.g. short weight, quality, price correction agreed with the supplier" />
      </Form.Item>
    </div>
  );
}

/** Debit note total ₹… (GST ₹…), from the server preview; Cancel, Save draft and Post return. */
function Footer({ form, bill, current, preview, onSaved, onClose }: EditorProps & { readonly preview: ReturnPreviewState }) {
  const { has } = usePermissions();
  const { save, post, cancel, busy } = useReturnActions(form, bill.billId, current, onSaved);
  const p = preview.preview;
  const total = p ? `Debit note total ${formatMoney(p.totalAmount)} (GST ${formatMoney(p.taxAmount)})` : 'Debit note total —';
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line pt-4">
      <span className="flex items-center gap-2 text-base font-semibold tabular-nums">{total}{preview.loading && <Spin size="small" />}</span>
      <Space wrap>
        <Button onClick={onClose}>Close</Button>
        {current && <Popconfirm title={`Cancel draft ${current.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel return</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {has(ReturnPermissions.post) && <Button type="primary" onClick={() => void post()} loading={busy}>Post return</Button>}
      </Space>
    </div>
  );
}

/** The purchase return drawer (SupplierBills.md §2.5): bill summary, lines with what they can still return, reason, round-off and totals. */
export function ReturnEditor(props: EditorProps) {
  const preview = useReturnPreview(props.form, props.bill.billId);
  return (
    <Form form={props.form} layout="vertical" className="flex flex-col gap-4">
      {props.current?.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${props.current.rejectionReason}`} />}
      {!props.bill.stockAvailable && <Alert type="warning" showIcon message="The stock could not be read from Inventory; saving checks it again." />}
      <Header bill={props.bill} />
      <ReturnLineGrid bill={props.bill} preview={preview.preview} />
      {preview.error && <Alert type="warning" showIcon message={preview.error} />}
      <Footer {...props} preview={preview} />
    </Form>
  );
}
