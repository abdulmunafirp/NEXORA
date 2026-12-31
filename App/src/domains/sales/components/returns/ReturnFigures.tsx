import { Alert, Descriptions } from 'antd';
import type { ReturnFigures as Figures, SalesReturnPreview } from '../../models/returnModels';
import { formatMoney } from '../../models/salesModels';

/** GST by head as on the invoice: IGST, or CGST with SGST / UTGST; cess when charged. */
function taxText(f: Figures) {
  const heads = f.igst > 0 ? [`IGST ${formatMoney(f.igst)}`] : [`CGST ${formatMoney(f.cgst)}`, f.utgst > 0 ? `UTGST ${formatMoney(f.utgst)}` : `SGST ${formatMoney(f.sgst)}`];
  if (f.cess > 0) heads.push(`cess ${formatMoney(f.cess)}`);
  return heads.join(' · ');
}

/** The credit note figures: taxable value, GST by head, round-off and the total. */
export function ReturnFigures({ value: f }: { readonly value: Figures }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 3 }}>
      <Descriptions.Item label="Taxable value">{formatMoney(f.taxable)}</Descriptions.Item>
      <Descriptions.Item label="GST">{taxText(f)}</Descriptions.Item>
      <Descriptions.Item label="Credit note total"><b>{formatMoney(f.total)}</b>{f.roundOff !== 0 && <span className="text-ink-muted"> (round-off {formatMoney(f.roundOff)})</span>}</Descriptions.Item>
    </Descriptions>
  );
}

/** The limits of the refunds, from the server: what is still owed on the invoice is settled first; cash only up to the invoice's cash. */
export function RefundLimits({ preview: p }: { readonly preview: SalesReturnPreview }) {
  const owed = p.invoiceOpen > 0 ? `${formatMoney(p.invoiceOpen)} is still owed on the invoice and is settled by the credit note first. ` : '';
  return <Alert type="info" showIcon message={`${owed}Refund up to ${formatMoney(p.refundableMax)}; cash up to ${formatMoney(p.cashRefundable)}. The rest stays as credit.`} />;
}
