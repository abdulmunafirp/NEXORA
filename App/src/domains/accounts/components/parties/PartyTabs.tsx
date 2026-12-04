import { Button, DatePicker, Input, Modal, Segmented, Table, Tag, Typography } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { LoadError } from '@/shared/components/LoadError';
import { datePattern, formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { usePartyLedger, usePartyOpenItems } from '../../hooks/usePartyData';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { formatAmount } from '../../models/amountFormat';
import type { Allocation, OpenItem, PartyLedgerLine } from '../../models/partyModels';
import { partyService } from '../../services/partyService';
import { AllocationDialog } from './AllocationDialog';
import { OPEN_ITEM_COLUMNS, partyBalanceText } from './partyColumns';

const LEDGER_COLUMNS = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, l: PartyLedgerLine) => formatAccountingDate(l.postingDate) },
  { key: 'number', title: 'Number', width: 160, render: (_: unknown, l: PartyLedgerLine) => l.journalNumber },
  { key: 'doc', title: 'Document', width: 130, render: (_: unknown, l: PartyLedgerLine) => l.documentRef ?? '', responsive: ['md' as const] },
  { key: 'description', title: 'Description', render: (_: unknown, l: PartyLedgerLine) => l.description, responsive: ['lg' as const] },
  { key: 'debit', title: 'Debit', width: 120, align: 'right' as const, render: (_: unknown, l: PartyLedgerLine) => formatAmount(l.debit || null) },
  { key: 'credit', title: 'Credit', width: 120, align: 'right' as const, render: (_: unknown, l: PartyLedgerLine) => formatAmount(l.credit || null) },
  { key: 'balance', title: 'Balance', width: 140, align: 'right' as const, render: (_: unknown, l: PartyLedgerLine) => partyBalanceText(l.balance) },
];

/** Opening balance, posted lines with running balance, closing balance (ReceivablesPayables.md §1.5). */
export function PartyLedgerTab({ partyId }: { readonly partyId: string }) {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().startOf('year'), dayjs()]);
  const { state, reload } = usePartyLedger(partyId, range[0].format('YYYY-MM-DD'), range[1].format('YYYY-MM-DD'));
  return (
    <div className="flex flex-col gap-3">
      <DatePicker.RangePicker value={range} format={datePattern()} allowClear={false} onChange={(v) => v?.[0] && v[1] && setRange([v[0], v[1]])} />
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      {state.data && (
        <>
          <Typography.Text>Opening balance: <b>{partyBalanceText(state.data.openingBalance)}</b></Typography.Text>
          <Table<PartyLedgerLine> rowKey={(l) => `${l.journalNumber}-${l.postingDate}-${l.balance}`} size="small" pagination={false} columns={LEDGER_COLUMNS}
            dataSource={[...state.data.lines]} scroll={{ x: 760, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No postings in the period.' }} />
          <Typography.Text>Closing balance: <b>{partyBalanceText(state.data.closingBalance)}</b></Typography.Text>
        </>
      )}
    </div>
  );
}

/** Open items oldest due first; "All" includes settled and reversed items. With `accounts.allocation.manage` each open item can be allocated. */
export function PartyOpenItemsTab({ partyId, canChange, onChanged }: { readonly partyId: string; readonly canChange: boolean; readonly onChanged: () => void }) {
  const [status, setStatus] = useState<'open' | 'all'>('open');
  const [allocating, setAllocating] = useState<OpenItem | null>(null);
  const { state, reload } = usePartyOpenItems(partyId, status === 'open' ? 'open' : null);
  const { has } = usePermissions();
  const canAllocate = canChange && has(AccountsPermissions.allocationManage);
  const items = state.data?.items ?? [];
  const actionColumn = { key: 'action', width: 110, render: (_: unknown, i: OpenItem) => (i.openAmount > 0 && i.status !== 'Reversed' ? <Button size="small" onClick={() => setAllocating(i)}>Allocate</Button> : null) };
  return (
    <div className="flex flex-col gap-3">
      <Segmented value={status} onChange={(v) => setStatus(v as 'open' | 'all')} options={[{ label: 'Open', value: 'open' }, { label: 'All', value: 'all' }]} className="self-start" />
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      <Table<OpenItem> rowKey={(i) => i.id} size="small" pagination={false} loading={state.phase === 'loading'} columns={canAllocate ? [...OPEN_ITEM_COLUMNS, actionColumn] : OPEN_ITEM_COLUMNS}
        dataSource={[...items]} scroll={{ x: 820, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No open items.' }} />
      {allocating && <AllocationDialog item={allocating} openItems={items} onClose={() => setAllocating(null)} onAllocated={() => { setAllocating(null); void reload(); onChanged(); }} />}
    </div>
  );
}

const ALLOCATION_COLUMNS = [
  { key: 'date', title: 'Allocated', width: 170, render: (_: unknown, a: Allocation) => formatDateTime(a.createdAt) },
  { key: 'debit', title: 'Debit item', render: (_: unknown, a: Allocation) => `${a.debitDocumentRef ?? ''} (${a.debitJournalNumber})` },
  { key: 'credit', title: 'Credit item', render: (_: unknown, a: Allocation) => `${a.creditDocumentRef ?? ''} (${a.creditJournalNumber})` },
  { key: 'amount', title: 'Amount', width: 130, align: 'right' as const, render: (_: unknown, a: Allocation) => formatAmount(a.amount) },
  { key: 'by', title: 'By', width: 150, responsive: ['lg' as const], render: (_: unknown, a: Allocation) => `${userLabel(a.createdByName)}${a.source === 'Voucher' ? ' (voucher)' : ''}` },
  { key: 'status', title: 'Status', width: 120, render: (_: unknown, a: Allocation) => (a.reversedAt ? <Tag title={a.reverseReason ?? ''}>Reversed</Tag> : <Tag color="success">Active</Tag>) },
];

/** Allocations of the party, newest first; active ones can be reversed with a reason (both open amounts come back). */
export function PartyAllocationsTab({ partyId, canChange, onChanged }: { readonly partyId: string; readonly canChange: boolean; readonly onChanged: () => void }) {
  const { state, reload } = useAsyncData((signal) => partyService.allocations(partyId, signal), [partyId]);
  const [reversing, setReversing] = useState<Allocation | null>(null);
  const { has } = usePermissions();
  const canReverse = canChange && has(AccountsPermissions.allocationManage);
  const actionColumn = { key: 'action', width: 100, render: (_: unknown, a: Allocation) => (a.reversedAt ? null : <Button size="small" danger onClick={() => setReversing(a)}>Reverse</Button>) };
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <>
      <Table<Allocation> rowKey="id" size="small" pagination={false} loading={state.phase === 'loading'} columns={canReverse ? [...ALLOCATION_COLUMNS, actionColumn] : ALLOCATION_COLUMNS}
        dataSource={[...(state.data ?? [])]} scroll={{ x: 860, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No allocations yet.' }} />
      {reversing && <ReverseAllocationDialog allocation={reversing} onClose={() => setReversing(null)} onReversed={() => { setReversing(null); void reload(); onChanged(); }} />}
    </>
  );
}

function ReverseAllocationDialog({ allocation, onClose, onReversed }: { readonly allocation: Allocation; readonly onClose: () => void; readonly onReversed: () => void }) {
  const [reason, setReason] = useState('');
  const { run, busy } = useAction();
  const reverse = () => void run(() => partyService.reverseAllocation(allocation.id, reason.trim()), { success: 'Allocation reversed.' }).then((r) => r && onReversed());
  return (
    <Modal open title={`Reverse allocation of ${formatAmount(allocation.amount)}`} okText="Reverse" okButtonProps={{ danger: true, loading: busy, disabled: reason.trim().length < 5 }} onCancel={onClose} onOk={reverse}>
      <Typography.Paragraph>Both open items get the amount back; the allocation stays in the history with your reason.</Typography.Paragraph>
      <Input.TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Reason (at least 5 characters)" aria-label="Reason" />
    </Modal>
  );
}
