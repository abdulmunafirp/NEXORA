import { Alert, Descriptions, Spin } from 'antd';
import type { InvoicePreviewState } from '../../hooks/useInvoicePreview';
import type { SalesInvoicePreview } from '../../models/invoiceModels';
import { formatMoney } from '../../models/salesModels';
import { approvalText } from './invoiceForm';

/** GST split: IGST between states, CGST + SGST (or UTGST) within one. */
function TaxItems({ preview: p }: { readonly preview: SalesInvoicePreview }) {
  if (p.interState) return <Descriptions.Item label="IGST">{formatMoney(p.igst)}</Descriptions.Item>;
  return (
    <>
      <Descriptions.Item label="CGST">{formatMoney(p.cgst)}</Descriptions.Item>
      <Descriptions.Item label={p.utgst > 0 ? 'UTGST' : 'SGST'}>{formatMoney(p.utgst > 0 ? p.utgst : p.sgst)}</Descriptions.Item>
    </>
  );
}

/** The invoice totals from the server price engine (SalesInvoices.md §1): components, discount, GST, round-off and total. */
export function InvoiceTotals({ state }: { readonly state: InvoicePreviewState }) {
  if (state.error) return <Alert type="warning" showIcon message="The invoice cannot be priced." description={state.error} />;
  const p = state.preview;
  if (!p) return <span className="text-ink-muted">{state.loading ? <Spin size="small" /> : 'Scan a tag to see the totals.'}</span>;
  return (
    <div className="flex flex-col gap-2">
      <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} title={<span>Totals {state.loading && <Spin size="small" />}</span>}>
        <Descriptions.Item label="Metal value">{formatMoney(p.metalValue)}</Descriptions.Item>
        <Descriptions.Item label="Value addition">{formatMoney(p.valueAddition)}</Descriptions.Item>
        <Descriptions.Item label="Making">{formatMoney(p.making)}</Descriptions.Item>
        {p.discount > 0 && <Descriptions.Item label="Discount">− {formatMoney(p.discount)}</Descriptions.Item>}
        <Descriptions.Item label="Stones">{formatMoney(p.stones)}</Descriptions.Item>
        <Descriptions.Item label="Hallmarking">{formatMoney(p.hallmarking)}</Descriptions.Item>
        <Descriptions.Item label="Taxable">{formatMoney(p.taxable)}</Descriptions.Item>
        <TaxItems preview={p} />
        {p.roundOff !== 0 && <Descriptions.Item label="Round-off">{formatMoney(p.roundOff)}</Descriptions.Item>}
        <Descriptions.Item label="Invoice total"><b className="text-base">{formatMoney(p.total)}</b></Descriptions.Item>
      </Descriptions>
      {p.approvalReasons.length > 0 && (
        <Alert type="info" showIcon message="This invoice will be sent for approval when posted." description={approvalText(p.approvalReasons)} />
      )}
    </div>
  );
}
