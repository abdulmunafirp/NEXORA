import { ThunderboltOutlined } from '@ant-design/icons';
import { Alert, Button, InputNumber, Modal, Table, Typography } from 'antd';
import { useState } from 'react';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { allocationTotal, roundAmount } from '../../models/allocationRules';
import { formatAmount } from '../../models/amountFormat';
import { OPEN_ITEM_KIND_LABEL, type AllocationPair, type OpenItem } from '../../models/partyModels';
import { partyService } from '../../services/partyService';

interface AllocationDialogProps {
  /** The item to settle (an invoice, a receipt advance …). */
  readonly item: OpenItem;
  /** The party's open items; the dialog offers those of the opposite side on the same control account. */
  readonly openItems: readonly OpenItem[];
  readonly onClose: () => void;
  readonly onAllocated: () => void;
}

function toPairs(item: OpenItem, amounts: ReadonlyMap<string, number>): AllocationPair[] {
  return [...amounts].filter(([, amount]) => amount > 0).map(([otherId, amount]) => (item.side === 'Dr'
    ? { debitOpenItemId: item.id, creditOpenItemId: otherId, amount }
    : { debitOpenItemId: otherId, creditOpenItemId: item.id, amount }));
}

function counterColumns(amounts: ReadonlyMap<string, number>, onAmount: (id: string, value: number) => void) {
  return [
    { key: 'due', title: 'Due', width: 110, render: (_: unknown, i: OpenItem) => formatAccountingDate(i.dueDate) },
    { key: 'doc', title: 'Document', render: (_: unknown, i: OpenItem) => `${i.documentRef ?? ''} (${i.journalNumber})` },
    { key: 'kind', title: 'Kind', width: 110, responsive: ['md' as const], render: (_: unknown, i: OpenItem) => OPEN_ITEM_KIND_LABEL[i.kind] },
    { key: 'open', title: 'Open', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => formatAmount(i.openAmount) },
    {
      key: 'amount', title: 'Allocate', width: 150,
      render: (_: unknown, i: OpenItem) => <InputNumber size="small" min={0} max={i.openAmount} className="w-full" value={amounts.get(i.id) ?? null} onChange={(v) => onAmount(i.id, roundAmount(v ?? 0))} aria-label={`Allocate to ${i.journalNumber}`} />,
    },
  ];
}

/** Allocates one open item against opposite-side items of the same party and account; "Suggest" fills oldest due first. GL is never changed. */
export function AllocationDialog({ item, openItems, onClose, onAllocated }: AllocationDialogProps) {
  const [amounts, setAmounts] = useState<ReadonlyMap<string, number>>(new Map());
  const { run, busy } = useAction();
  const counters = openItems.filter((o) => o.side !== item.side && o.ledgerAccountId === item.ledgerAccountId && o.openAmount > 0 && o.status !== 'Reversed');
  const total = allocationTotal(amounts);
  const setAmount = (id: string, value: number) => { const next = new Map(amounts); if (value > 0) next.set(id, value); else next.delete(id); setAmounts(next); };
  const suggest = () => void run(() => partyService.suggest(item.partyId, item.id)).then((s) => s && setAmounts(new Map(s.items.map((p) => [item.side === 'Dr' ? p.creditOpenItemId : p.debitOpenItemId, p.amount]))));
  const allocate = () => void run(() => partyService.allocate(item.partyId, toPairs(item, amounts)), { success: 'Allocated.' }).then((r) => r && onAllocated());
  return (
    <Modal open width={860} title={`Allocate ${item.documentRef ?? item.journalNumber}`} okText="Allocate" onCancel={onClose} onOk={allocate} okButtonProps={{ loading: busy, disabled: total <= 0 || total > item.openAmount }}>
      <div className="flex flex-col gap-3">
        <Typography.Text>Open on this item: <b>{formatAmount(item.openAmount)}</b> · allocating <b>{formatAmount(total)}</b>. Allocation only matches items of the sub-ledger; the general ledger does not change.</Typography.Text>
        {total > item.openAmount && <Alert type="error" showIcon message="The total exceeds the open amount of this item." />}
        <Button icon={<ThunderboltOutlined />} className="self-start" onClick={suggest} disabled={busy || counters.length === 0}>Suggest oldest first</Button>
        <Table<OpenItem> rowKey="id" size="small" pagination={false} columns={counterColumns(amounts, setAmount)} dataSource={counters} scroll={{ x: 640, y: 320 }} locale={{ emptyText: 'No open items on the other side.' }} />
      </div>
    </Modal>
  );
}
