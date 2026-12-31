import { Alert, Descriptions, Spin } from 'antd';
import { formatMoney, type PricePreview } from '../models/salesModels';
import type { PreviewState } from '../hooks/usePricePreview';

/** GST split of the preview: IGST between states, CGST + SGST (or UTGST) within one. */
function TaxItems({ preview: p }: { readonly preview: PricePreview }) {
  if (p.interState) return <Descriptions.Item label="IGST">{formatMoney(p.igst)}</Descriptions.Item>;
  return (
    <>
      <Descriptions.Item label="CGST">{formatMoney(p.cgst)}</Descriptions.Item>
      <Descriptions.Item label={p.utgst > 0 ? 'UTGST' : 'SGST'}>{formatMoney(p.utgst > 0 ? p.utgst : p.sgst)}</Descriptions.Item>
    </>
  );
}

/** The live estimate of the order from the price engine (SalesOrders.md §1): components, GST, total and the suggested advance. */
export function OrderSummary({ state, advancePercent }: { readonly state: PreviewState; readonly advancePercent: number }) {
  if (state.error) return <Alert type="warning" showIcon message="The estimate cannot be worked out yet." description={state.error} />;
  const p = state.preview;
  if (!p) return <span className="text-ink-muted">{state.loading ? <Spin size="small" /> : 'Fill in an item to see the estimate.'}</span>;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} title={<span>Estimate {state.loading && <Spin size="small" />}</span>}>
      <Descriptions.Item label="Metal value">{formatMoney(p.metalValue)}</Descriptions.Item>
      <Descriptions.Item label="Value addition">{formatMoney(p.valueAddition)}</Descriptions.Item>
      <Descriptions.Item label="Making">{formatMoney(p.making)}</Descriptions.Item>
      <Descriptions.Item label="Stones">{formatMoney(p.stones)}</Descriptions.Item>
      <Descriptions.Item label="Hallmarking">{formatMoney(p.hallmarking)}</Descriptions.Item>
      <Descriptions.Item label="Taxable">{formatMoney(p.taxable)}</Descriptions.Item>
      <TaxItems preview={p} />
      {p.roundOff !== 0 && <Descriptions.Item label="Round-off">{formatMoney(p.roundOff)}</Descriptions.Item>}
      <Descriptions.Item label="Estimated total"><b>{formatMoney(p.total)}</b></Descriptions.Item>
      <Descriptions.Item label={`Suggested advance ${advancePercent}%`}>{formatMoney(p.suggestedAdvance)}</Descriptions.Item>
    </Descriptions>
  );
}
