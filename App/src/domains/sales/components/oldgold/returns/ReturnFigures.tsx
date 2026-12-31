import { Descriptions, Skeleton } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import type { OldGoldReturnPreview } from '../../../models/oldGoldReturnModels';
import { formatMoney, formatWeight } from '../../../models/salesModels';
import { GainLoss } from './ReturnParts';

/** The balance, then Cash / Bank the rate basis and amount, Gold the lots' fine; carried value and gain / loss with inventory.cost.view. */
export function ReturnFigures({ value: p }: { readonly value: OldGoldReturnPreview }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 3 }}>
      <Descriptions.Item label="Balance">{formatWeight(p.balanceFine)} g {p.metalCode} · available {formatWeight(p.availableFine)} g</Descriptions.Item>
      <Descriptions.Item label="Returned">{formatWeight(p.fineWeight)} g fine</Descriptions.Item>
      {p.carriedReleased !== null && <Descriptions.Item label="Carried value released">{formatMoney(p.carriedReleased)}</Descriptions.Item>}
      {p.fineRate !== null && (
        <Descriptions.Item label="Rate basis">{p.metalCode} {p.basisPurityCode} at {formatMoney(p.basisRate)}/g → fine {formatMoney(p.fineRate)}/g</Descriptions.Item>)}
      {p.amount !== null && <Descriptions.Item label="Amount paid"><b className="tabular-nums">{formatMoney(p.amount)}</b></Descriptions.Item>}
      {p.lines.length > 0 && <Descriptions.Item label="Lots' fine">{formatWeight(p.lotFine)} g</Descriptions.Item>}
      {p.gainLoss !== null && <Descriptions.Item label="Gain / loss"><GainLoss value={p.gainLoss} /></Descriptions.Item>}
    </Descriptions>
  );
}

/** The preview as it loads; nothing until the return is complete. */
export function ReturnPreviewBlock({ state, reload }: { readonly state: AsyncData<OldGoldReturnPreview | null>; readonly reload: () => Promise<void> }) {
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (state.phase === 'loading' && !state.data) return <Skeleton active paragraph={{ rows: 1 }} />;
  if (!state.data) return <div className="text-ink-muted">Choose the customer, the balance, the fine weight and (in gold) the lots to see the server&apos;s figures.</div>;
  return <ReturnFigures value={state.data} />;
}
