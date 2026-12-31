import { Alert, Button, Skeleton } from 'antd';
import { useMemo, useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { MetalSettlement } from '../models/jobWorkModels';
import { jobWorkFormService } from '../services/jobWorkService';
import { SettlementEditor } from './jobwork/MetalSettlementDrawer';

interface PanelProps {
  readonly unitId: string | null;
  readonly partyId: string | null;
  readonly onChanged: () => void;
  readonly onClose: () => void;
}

/**
 * The payment modal's *Fine gold weight* side (KarigarJobWork.md §2.1): the karigar's owed metal paid with metal from stock. The settlement is
 * saved as a draft or submitted for approval; it posts (stock out, payable relieved) once approved.
 */
export function FineGoldSettlementPanel({ unitId, partyId, onChanged, onClose }: PanelProps) {
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  const [settlement, setSettlement] = useState<MetalSettlement | null>(null);
  const defaults = useMemo(() => ({ unitId, partyId }), [unitId, partyId]);
  const saved = (s: MetalSettlement) => { setSettlement(s); onChanged(); };
  if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
  if (!options.state.data) return <Skeleton active />;
  if (settlement && settlement.status !== 'Draft') {
    return (
      <div className="flex flex-col gap-4">
        <Alert type="success" showIcon message={`Settlement ${settlement.draftRef} submitted for approval; it posts once approved (Karigar metal → Settlements).`} />
        <Button className="self-end" onClick={onClose}>Close</Button>
      </div>
    );
  }
  return <SettlementEditor options={options.state.data} current={settlement} defaults={defaults} onSaved={saved} onClose={onClose} />;
}
