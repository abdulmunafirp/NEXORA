import { Button, Drawer, Popconfirm, Skeleton, Tag } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { usePartyBranches, usePartyFormOptions, usePartyMaster } from '../hooks/usePartyMasterData';
import { typePermissions } from '../models/mastersPermissions';
import type { PartyMaster, PartySide } from '../models/partyMasterModels';
import { partyMasterService } from '../services/partyMasterService';
import { PartyEditor } from './party/PartyEditor';

interface PartyMasterDrawerProps {
  /** The party to open, or null for a new one. */
  readonly partyId: string | null;
  readonly side: PartySide;
  /** False while the company is still maintained in Phase 2B. */
  readonly canWrite: boolean;
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

/** Deactivate / reactivate (not for walk-in customers); open balances come back as warnings, not refusals. */
function StatusAction({ party, onChanged }: { readonly party: PartyMaster; readonly onChanged: (p: PartyMaster) => void }) {
  const { run, busy } = useAction();
  const action = party.active ? 'deactivate' : 'reactivate';
  const change = () => void run(() => partyMasterService.setStatus(party, action), { success: party.active ? 'Party deactivated.' : 'Party reactivated.' }).then((p) => p && onChanged(p));
  return (
    <Popconfirm title={party.active ? 'Deactivate this party? It can no longer be chosen on new documents.' : 'Reactivate this party?'} onConfirm={change}>
      <Button danger={party.active} loading={busy}>{party.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

function drawerTitle(party: PartyMaster | null, side: PartySide) {
  if (!party) return side === 'Customer' ? 'New customer' : 'New supplier or karigar';
  return <span>{party.code} · {party.name} {party.isWalkIn && <Tag color="blue">Walk-in</Tag>}</span>;
}

/** Create a party, or view / edit one with its KYC, ledger, open items and allocations (PartyMaster.md §1.10). */
export function PartyMasterDrawer({ partyId, side, canWrite, onClose, onChanged }: PartyMasterDrawerProps) {
  const size = useDrawerSize(820);
  const [openedId, setOpenedId] = useState(partyId);
  const { state, reload } = usePartyMaster(openedId);
  const options = usePartyFormOptions();
  const branches = usePartyBranches();
  const { has } = usePermissions();
  const saved = (p: PartyMaster) => { setOpenedId(p.id); void reload(); onChanged(); };
  const party = state.data ?? null;
  const canChangeStatus = party && canWrite && !party.isWalkIn && typePermissions(party.partyType, 'deactivate').every(has);
  const body = () => {
    if (openedId && state.phase === 'failed' && !party) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((openedId && !party) || !options.state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <PartyEditor key={party ? `${party.id}:${party.rowVersion}` : 'new'} party={party} side={side} canWrite={canWrite} options={options.state.data}
      branches={branches.state.data ?? null} onSaved={saved} onLedgerChanged={onChanged} />;
  };
  return <Drawer open title={drawerTitle(party, side)} onClose={onClose} size={size} destroyOnHidden extra={canChangeStatus ? <StatusAction party={party} onChanged={saved} /> : null}>{body()}</Drawer>;
}
