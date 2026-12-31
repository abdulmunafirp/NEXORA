import { Alert, Descriptions, Skeleton } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import type { OldGoldPreview } from '../../models/oldGoldModels';
import { formatMoney, formatWeight } from '../../models/salesModels';

/** The totals and the rate basis: the board rate of the metal's basis purity, converted to a fine (999.9) rate. */
export function OldGoldFigures({ value: p }: { readonly value: OldGoldPreview }) {
  return (
    <div className="flex flex-col gap-2">
      <Descriptions size="small" bordered column={{ xs: 1, md: 3 }}>
        <Descriptions.Item label="Rate basis">{p.metalCode} {p.basisPurityCode} at {formatMoney(p.basisRate)}/g → fine {formatMoney(p.fineRate)}/g</Descriptions.Item>
        <Descriptions.Item label="Net / fine">{formatWeight(p.netWeight)} g / {formatWeight(p.fineWeight)} g</Descriptions.Item>
        <Descriptions.Item label="Credited fine">{formatWeight(p.creditedFineWeight)} g</Descriptions.Item>
        <Descriptions.Item label="Value" span={3}><b className="tabular-nums">{formatMoney(p.totalValue)}</b></Descriptions.Item>
      </Descriptions>
      {p.kycRequired && <Alert type="warning" showIcon message="KYC needed" description="The value reaches the KYC threshold: the customer's verified KYC is checked when the receipt is posted (a walk-in cannot be posted)." />}
    </div>
  );
}

/** The preview as it loads; nothing until the lines are complete. */
export function OldGoldPreviewBlock({ state, reload }: { readonly state: AsyncData<OldGoldPreview | null>; readonly reload: () => Promise<void> }) {
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (state.phase === 'loading' && !state.data) return <Skeleton active paragraph={{ rows: 1 }} />;
  if (!state.data) return <div className="text-ink-muted">Enter the location and every line&apos;s category and gross weight to see the server&apos;s figures.</div>;
  return <OldGoldFigures value={state.data} />;
}
