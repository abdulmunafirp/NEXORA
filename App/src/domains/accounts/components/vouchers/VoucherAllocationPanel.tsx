import { ThunderboltOutlined } from '@ant-design/icons';
import { Alert, Button, InputNumber, Space, Table, Typography } from 'antd';
import { useEffect, useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { AllocationDraft } from '../../hooks/useVoucherEditor';
import { allocationTotal, roundAmount, suggestOldestFirst } from '../../models/allocationRules';
import { formatAmount } from '../../models/amountFormat';
import { OPEN_ITEM_KIND_LABEL, type OpenItem } from '../../models/partyModels';
import type { VoucherType } from '../../models/voucherModels';
import { voucherService } from '../../services/voucherService';

interface VoucherAllocationPanelProps {
  readonly type: VoucherType;
  readonly partyId: string;
  /** The voucher's amount on the party's lines – the most that can be allocated. */
  readonly partyAmount: number;
  readonly allocations: AllocationDraft;
  readonly editable: boolean;
  readonly onChange: (next: AllocationDraft) => void;
}

/** Amount input per open item, limited to its open amount. */
function allocationColumns(allocations: AllocationDraft, editable: boolean, onAmount: (id: string, value: number) => void) {
  return [
    { key: 'due', title: 'Due', width: 110, render: (_: unknown, i: OpenItem) => formatAccountingDate(i.dueDate) },
    { key: 'doc', title: 'Document', render: (_: unknown, i: OpenItem) => `${i.documentRef ?? ''} (${i.journalNumber})` },
    { key: 'kind', title: 'Kind', width: 110, responsive: ['md' as const], render: (_: unknown, i: OpenItem) => OPEN_ITEM_KIND_LABEL[i.kind] },
    { key: 'open', title: 'Open', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => formatAmount(i.openAmount) },
    {
      key: 'allocate', title: 'Settle now', width: 160, align: 'right' as const,
      render: (_: unknown, i: OpenItem) => (editable
        ? <InputNumber size="small" min={0} max={i.openAmount} className="w-full" value={allocations.get(i.id) ?? null} onChange={(v) => onAmount(i.id, roundAmount(v ?? 0))} aria-label={`Amount to settle on ${i.journalNumber}`} />
        : formatAmount(allocations.get(i.id) ?? null)),
    },
  ];
}

/**
 * Receipt / payment allocation panel (ReceivablesPayables.md §1.4 step 4): the party's open items on the opposite side; the
 * amounts are applied when the voucher posts, the rest stays open as an advance. Pre-filled oldest first when the company
 * setting asks for it.
 */
export function VoucherAllocationPanel({ type, partyId, partyAmount, allocations, editable, onChange }: VoucherAllocationPanelProps) {
  const { state, reload } = useAsyncData((signal) => voucherService.formOpenItems(partyId, type, signal), [partyId, type]);
  const items = state.data?.items ?? [];
  /** The user changed the amounts (or asked for the suggestion): no automatic pre-fill any more. */
  const [touched, setTouched] = useState(false);
  useEffect(() => {
    if (!editable || touched || allocations.size > 0 || !state.data?.autoSuggest || partyAmount <= 0 || state.data.items.length === 0) return;
    onChange(suggestOldestFirst(state.data.items, partyAmount));
  }, [editable, touched, allocations.size, state.data, partyAmount, onChange]);
  const setAmount = (id: string, value: number) => { setTouched(true); const next = new Map(allocations); if (value > 0) next.set(id, value); else next.delete(id); onChange(next); };
  const total = allocationTotal(allocations);
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <div className="flex flex-col gap-2">
      <Space wrap className="justify-between">
        <Typography.Text>Settled now: <b>{formatAmount(total)}</b> of {formatAmount(partyAmount)} · advance left: <b>{formatAmount(roundAmount(Math.max(partyAmount - total, 0)))}</b></Typography.Text>
        {editable && <Button size="small" icon={<ThunderboltOutlined />} disabled={items.length === 0 || partyAmount <= 0} onClick={() => { setTouched(true); onChange(suggestOldestFirst(items, partyAmount)); }}>Suggest oldest first</Button>}
      </Space>
      {total > partyAmount && <Alert type="error" showIcon message="The amounts to settle exceed the voucher's amount for this party." />}
      <Table<OpenItem> rowKey="id" size="small" pagination={false} loading={state.phase === 'loading'} columns={allocationColumns(allocations, editable, setAmount)} dataSource={[...items]}
        scroll={{ x: 640 }} locale={{ emptyText: type === 'Receipt' ? 'No open invoices for this customer.' : 'No open bills for this supplier.' }} />
    </div>
  );
}
