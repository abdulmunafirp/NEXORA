import { Button, Descriptions, Table, Typography } from 'antd';
import type { ReactNode } from 'react';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useJournalApprovalTrail } from '../../hooks/useApprovalData';
import { useJournalGlEntries } from '../../hooks/useJournalData';
import { formatAmount } from '../../models/amountFormat';
import type { GlEntry, Journal } from '../../models/journalModels';
import { ApprovalTrail } from '../approvals/ApprovalTrail';

interface JournalPostingDetailsProps {
  readonly journal: Journal;
  /** Opens another journal (original ↔ reversal); absent where navigation is not offered. */
  readonly onOpen?: ((journalId: string) => void) | undefined;
}

function glColumns(journal: Journal) {
  const account = (e: GlEntry) => journal.lines.find((l) => l.lineNo === e.lineNo);
  return [
    { key: 'no', title: '#', width: 48, render: (_: unknown, e: GlEntry) => e.lineNo },
    { key: 'account', title: 'Account', render: (_: unknown, e: GlEntry) => (account(e)?.accountCode ? `${account(e)?.accountCode} ${account(e)?.accountName ?? ''}` : e.ledgerAccountId) },
    { key: 'debit', title: 'Debit', width: 140, align: 'right' as const, render: (_: unknown, e: GlEntry) => formatAmount(e.baseDebit || null) },
    { key: 'credit', title: 'Credit', width: 140, align: 'right' as const, render: (_: unknown, e: GlEntry) => formatAmount(e.baseCredit || null) },
    { key: 'description', title: 'Description', render: (_: unknown, e: GlEntry) => e.description, responsive: ['lg' as const] },
  ];
}

/** Posted facts with links between original and reversal (PostingEngine.md §1.6). */
function PostedFacts({ journal, onOpen }: JournalPostingDetailsProps) {
  const link = (id: string, text: string) => (onOpen ? <Button type="link" className="p-0!" onClick={() => onOpen(id)}>{text}</Button> : text);
  const items: { label: string; children: ReactNode }[] = [
    { label: 'Number', children: <b>{journal.number}</b> },
    { label: 'Posted', children: journal.postedAt ? `${formatDateTime(journal.postedAt)} · ${userLabel(journal.postedByName)}` : '—' },
  ];
  if (journal.reversalOfJournalId) items.push({ label: 'Reversal of', children: link(journal.reversalOfJournalId, 'Open the original journal') });
  if (journal.reversedByJournalId) items.push({ label: 'Reversed by', children: link(journal.reversedByJournalId, 'Open the reversal journal') });
  return <Descriptions size="small" bordered column={{ xs: 1, md: 2 }} items={items} />;
}

/** Number, GL rows and links of a posted journal, and the approval trail of any submitted journal. */
export function JournalPostingDetails({ journal, onOpen }: JournalPostingDetailsProps) {
  const posted = journal.number !== null;
  const gl = useJournalGlEntries(journal.id, posted);
  const trail = useJournalApprovalTrail(journal.journalType === 'Reversal' ? null : journal.id, journal.journalType);
  return (
    <div className="flex flex-col gap-4">
      {posted && <PostedFacts journal={journal} onOpen={onOpen} />}
      {posted && <Typography.Title level={5} className="mb-0!">General ledger rows</Typography.Title>}
      {posted && gl.state.phase === 'failed' && <LoadError error={gl.state.error} onRetry={() => void gl.reload()} />}
      {posted && gl.state.data && (
        <Table<GlEntry> rowKey={(e) => e.lineNo} size="small" pagination={false} columns={glColumns(journal)} dataSource={[...gl.state.data]} scroll={{ x: 640, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} />
      )}
      {trail.state.data && <ApprovalTrail instances={trail.state.data} />}
    </div>
  );
}
