import { Tag } from 'antd';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatAmount } from '../../models/amountFormat';
import { OPEN_ITEM_KIND_LABEL, OPEN_ITEM_STATUS_VIEW, type OpenItem } from '../../models/partyModels';

/** Balance with its meaning: positive = the party owes us, negative = we owe it (or hold its advance). */
export function partyBalanceText(balance: number): string {
  if (balance === 0) return '0';
  return balance > 0 ? `${formatAmount(balance)} Dr` : `${formatAmount(-balance)} Cr`;
}

/** Columns of an open-item table (party drawer). */
export const OPEN_ITEM_COLUMNS = [
  { key: 'due', title: 'Due', width: 110, render: (_: unknown, i: OpenItem) => formatAccountingDate(i.dueDate) },
  { key: 'doc', title: 'Document', render: (_: unknown, i: OpenItem) => `${i.documentRef ?? ''} (${i.journalNumber})` },
  { key: 'kind', title: 'Kind', width: 110, render: (_: unknown, i: OpenItem) => OPEN_ITEM_KIND_LABEL[i.kind], responsive: ['md' as const] },
  { key: 'original', title: 'Amount', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => `${formatAmount(i.originalAmount)} ${i.side}` },
  { key: 'open', title: 'Open', width: 130, align: 'right' as const, render: (_: unknown, i: OpenItem) => formatAmount(i.openAmount) },
  { key: 'status', title: 'Status', width: 140, render: (_: unknown, i: OpenItem) => <Tag color={OPEN_ITEM_STATUS_VIEW[i.status].color}>{OPEN_ITEM_STATUS_VIEW[i.status].label}</Tag> },
];
