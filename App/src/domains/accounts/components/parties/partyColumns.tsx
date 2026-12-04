import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatAmount } from '../../models/amountFormat';
import { OPEN_ITEM_KIND_LABEL, OPEN_ITEM_STATUS_VIEW, PARTY_TYPES, type OpenItem, type PartyListItem } from '../../models/partyModels';

/** Balance with its meaning: positive = the party owes us, negative = we owe it (or hold its advance). */
export function partyBalanceText(balance: number): string {
  if (balance === 0) return '0';
  return balance > 0 ? `${formatAmount(balance)} Dr` : `${formatAmount(-balance)} Cr`;
}

/** Columns of the party list (screen and export); keys match the server's sort and filter names. */
export const PARTY_COLUMNS: readonly DataColumn<PartyListItem>[] = [
  { key: 'code', title: 'Code', value: (p) => p.code, sortable: true, width: 130, render: (p) => <b>{p.code}</b> },
  { key: 'name', title: 'Name', value: (p) => p.name, sortable: true, ellipsis: true },
  {
    key: 'partyType', title: 'Type', value: (p) => p.partyType, sortable: true, width: 120,
    filterOptions: PARTY_TYPES.map((t) => ({ label: t, value: t })), render: (p) => <Tag>{p.partyType}</Tag>,
  },
  { key: 'category', title: 'Category', value: (p) => p.category ?? '', searchable: true, width: 130, responsive: ['md'] },
  { key: 'taxIdMasked', title: 'Tax id', value: (p) => p.taxIdMasked ?? '', width: 130, responsive: ['lg'] },
  { key: 'balance', title: 'Open balance', value: (p) => p.balance, exportValue: (p) => partyBalanceText(p.balance), width: 160, render: (p) => <span className="tabular-nums">{partyBalanceText(p.balance)}</span> },
  { key: 'openItemCount', title: 'Open items', value: (p) => p.openItemCount, width: 110, responsive: ['md'] },
  activeColumn<PartyListItem>(),
];

/** Columns of an open-item table (party drawer). */
export const OPEN_ITEM_COLUMNS = [
  { key: 'due', title: 'Due', width: 110, render: (_: unknown, i: OpenItem) => formatAccountingDate(i.dueDate) },
  { key: 'doc', title: 'Document', render: (_: unknown, i: OpenItem) => `${i.documentRef ?? ''} (${i.journalNumber})` },
  { key: 'kind', title: 'Kind', width: 110, render: (_: unknown, i: OpenItem) => OPEN_ITEM_KIND_LABEL[i.kind], responsive: ['md' as const] },
  { key: 'original', title: 'Amount', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => `${formatAmount(i.originalAmount)} ${i.side}` },
  { key: 'open', title: 'Open', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => formatAmount(i.openAmount) },
  { key: 'status', title: 'Status', width: 140, render: (_: unknown, i: OpenItem) => <Tag color={OPEN_ITEM_STATUS_VIEW[i.status].color}>{OPEN_ITEM_STATUS_VIEW[i.status].label}</Tag> },
];
