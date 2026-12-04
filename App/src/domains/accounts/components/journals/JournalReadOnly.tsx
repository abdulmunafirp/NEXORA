import { AttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { Alert, Descriptions, Table, Tag, Timeline, Typography } from 'antd';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { formatAmount } from '../../models/amountFormat';
import { JOURNAL_STATUS_VIEW, type Journal, type JournalLine } from '../../models/journalModels';
import { JournalAuthorship } from './JournalAuthorship';
import { JournalPostingDetails } from './JournalPostingDetails';
import { JournalTotals } from './JournalTotals';

const LINE_COLUMNS = [
  { key: 'no', title: '#', width: 48, render: (_: unknown, l: JournalLine) => l.lineNo },
  { key: 'account', title: 'Account', render: (_: unknown, l: JournalLine) => (l.accountCode ? `${l.accountCode} ${l.accountName ?? ''}` : '—') },
  { key: 'party', title: 'Party', width: 180, render: (_: unknown, l: JournalLine) => (l.partyName ? `${l.partyCode ?? ''} ${l.partyName}${l.documentRef ? ` · ${l.documentRef}` : ''}` : ''), responsive: ['md' as const] },
  { key: 'branch', title: 'Branch', width: 120, render: (_: unknown, l: JournalLine) => l.unitCode ?? '—', responsive: ['md' as const] },
  { key: 'debit', title: 'Debit', width: 140, align: 'right' as const, render: (_: unknown, l: JournalLine) => formatAmount(l.debit || null) },
  { key: 'credit', title: 'Credit', width: 140, align: 'right' as const, render: (_: unknown, l: JournalLine) => formatAmount(l.credit || null) },
  { key: 'description', title: 'Description', render: (_: unknown, l: JournalLine) => (l.isGenerated ? `${l.description ?? ''} (bank / cash line)` : l.description ?? ''), responsive: ['lg' as const] },
];

/** A journal that is no longer a draft (or one the user may not edit): facts, lines, totals, posting details, approval trail and history. */
export function JournalReadOnly({ journal, onOpen }: { readonly journal: Journal; readonly onOpen?: (journalId: string) => void }) {
  return (
    <div className="flex flex-col gap-4">
      {!journal.accountNamesAvailable && <Alert type="warning" showIcon message="Account names are not available right now (Accounting Configuration did not answer)." />}
      {journal.cancelReason && <Alert type="info" showIcon message={`Cancelled: ${journal.cancelReason}`} />}
      {journal.rejectionComment && <Alert type="error" showIcon message={`Rejected: ${journal.rejectionComment}`} />}
      <JournalAuthorship journal={journal} />
      <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} items={[
        { label: 'Status', children: <Tag color={JOURNAL_STATUS_VIEW[journal.status].color}>{JOURNAL_STATUS_VIEW[journal.status].label}</Tag> },
        { label: 'Date', children: formatAccountingDate(journal.journalDate) },
        { label: 'Branch', children: journal.unitCode ?? '—' },
        { label: 'Narration', children: journal.narration, span: { xs: 1, md: 3 } },
      ]} />
      <Table<JournalLine> rowKey={(l) => l.lineNo} size="small" pagination={false} columns={LINE_COLUMNS} dataSource={[...journal.lines]} scroll={{ x: 720, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} />
      <JournalTotals debit={journal.totalDebit} credit={journal.totalCredit} difference={journal.totalDebit - journal.totalCredit} count={journal.lines.length} currencyCode={journal.currencyCode} />
      <JournalPostingDetails journal={journal} {...(onOpen ? { onOpen } : {})} />
      <AttachmentsPanel journalId={journal.id} status={journal.status} journalType={journal.journalType} />
      <Typography.Title level={5} className="mb-0!">History</Typography.Title>
      <Timeline items={journal.history.map((h) => ({
        key: `${h.changedAt}-${h.toStatus}`,
        children: <span>{JOURNAL_STATUS_VIEW[h.toStatus].label} · <Typography.Text type="secondary">{formatDateTime(h.changedAt)} · {userLabel(h.changedByName)}</Typography.Text>{h.comment ? ` – ${h.comment}` : ''}</span>,
      }))} />
    </div>
  );
}
