import { CheckCircleOutlined, EyeOutlined } from '@ant-design/icons';
import { Button, Input, Select, Space, Table, Tag, Typography } from 'antd';
import { useState } from 'react';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { IconAction } from '@/shared/components/IconAction';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { usePartyKyc } from '../../hooks/usePartyMasterData';
import { matchesKycPattern, type KycType, type PartyKyc, type PartyKycStatus } from '../../models/partyMasterModels';
import { partyMasterService } from '../../services/partyMasterService';

interface PartyKycTabProps {
  readonly partyId: string;
  readonly kycTypes: readonly KycType[];
  /** `parties.kyc.edit`: add, verify and reveal numbers. */
  readonly canEdit: boolean;
}

/** Type and number of a new record; the number is checked against the type's pattern before it is sent. */
function AddKycForm({ partyId, kycTypes, onAdded }: { readonly partyId: string; readonly kycTypes: readonly KycType[]; readonly onAdded: () => void }) {
  const [typeId, setTypeId] = useState<string | undefined>(undefined);
  const [number, setNumber] = useState('');
  const { run, busy } = useAction();
  const type = kycTypes.find((t) => t.id === typeId);
  const valid = !!type && matchesKycPattern(type, number.trim());
  const add = () => void run(() => partyMasterService.addKyc(partyId, typeId ?? '', number.trim()), { success: 'KYC record saved.' })
    .then((r) => { if (r) { setNumber(''); onAdded(); } });
  return (
    <div className="flex flex-col gap-1">
      <Space.Compact className="w-full">
        <Select className="w-48" placeholder="Document type" value={typeId} onChange={setTypeId} options={kycTypes.map((t) => ({ value: t.id, label: t.name }))} aria-label="KYC document type" />
        <Input value={number} onChange={(e) => setNumber(e.target.value)} placeholder="Document number" autoComplete="off" aria-label="KYC document number" status={number && !valid ? 'warning' : ''} />
        <Button type="primary" disabled={!valid} loading={busy} onClick={add}>Add</Button>
      </Space.Compact>
      <Typography.Text type="secondary">
        {type && !type.storeFullNumber ? 'Only the last 4 characters are stored. ' : ''}A new record replaces the active record of the same type (kept as history).
      </Typography.Text>
    </div>
  );
}

/** Row actions: reveal the stored number (audited) and verify an active, unverified record. */
function KycActions({ partyId, record, onRevealed, onVerified }: { readonly partyId: string; readonly record: PartyKyc; readonly onRevealed: (number: string) => void; readonly onVerified: () => void }) {
  const reveal = useAction();
  const verify = useAction();
  const show = () => void reveal.run(() => partyMasterService.kycNumber(partyId, record.id)).then((r) => r && onRevealed(r.number));
  const confirm = () => void verify.run(() => partyMasterService.verifyKyc(partyId, record.id), { success: 'KYC record verified.' }).then((r) => r && onVerified());
  return (
    <Space size={0}>
      <IconAction title="Show the number (recorded in the audit log)" tone="view" icon={<EyeOutlined />} loading={reveal.busy} onClick={show} />
      {record.active && !record.verifiedAt && <IconAction title="Mark as verified" tone="success" icon={<CheckCircleOutlined />} loading={verify.busy} onClick={confirm} />}
    </Space>
  );
}

function kycColumns(revealed: Readonly<Record<string, string>>) {
  return [
    { key: 'type', title: 'Type', render: (_: unknown, k: PartyKyc) => k.typeName },
    { key: 'number', title: 'Number', width: 170, render: (_: unknown, k: PartyKyc) => <span className="tabular-nums">{revealed[k.id] ?? k.numberMasked}</span> },
    { key: 'verified', title: 'Verified', width: 200, render: (_: unknown, k: PartyKyc) => (k.verifiedAt ? `${formatDateTime(k.verifiedAt)} · ${userLabel(k.verifiedBy)}` : <Tag color="warning">Not verified</Tag>) },
    { key: 'status', title: 'Status', width: 110, render: (_: unknown, k: PartyKyc) => (k.active ? <Tag color="success">Current</Tag> : <Tag>Replaced</Tag>) },
    { key: 'added', title: 'Added', width: 170, responsive: ['lg' as const], render: (_: unknown, k: PartyKyc) => formatDateTime(k.createdAt) },
  ];
}

function KycStatusLine({ status }: { readonly status: PartyKycStatus }) {
  return status.hasVerifiedId
    ? <Tag color="success" className="self-start">Verified id on file ({status.types.join(', ')})</Tag>
    : <Tag color="warning" className="self-start">No verified id: invoices above the KYC threshold need one</Tag>;
}

/** KYC records of the party (PartyMaster.md §1.5): masked numbers, verification and history. */
export function PartyKycTab({ partyId, kycTypes, canEdit }: PartyKycTabProps) {
  const { state, reload } = usePartyKyc(partyId);
  const [revealed, setRevealed] = useState<Record<string, string>>({});
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
  const actions = { key: 'actions', width: 90, render: (_: unknown, k: PartyKyc) => (
    <KycActions partyId={partyId} record={k} onRevealed={(n) => setRevealed((r) => ({ ...r, [k.id]: n }))} onVerified={() => void reload()} />
  ) };
  return (
    <div className="flex flex-col gap-3">
      {state.data && <KycStatusLine status={state.data.status} />}
      {canEdit && <AddKycForm partyId={partyId} kycTypes={kycTypes} onAdded={() => void reload()} />}
      <Table<PartyKyc> rowKey="id" size="small" pagination={false} loading={state.phase === 'loading'} dataSource={[...(state.data?.records ?? [])]}
        columns={canEdit ? [...kycColumns(revealed), actions] : kycColumns(revealed)} scroll={{ x: 760, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No KYC documents yet.' }} />
    </div>
  );
}
