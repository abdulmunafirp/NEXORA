import { Tag } from 'antd';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { EXCEPTION_STATUS_VIEW, REASON_LABEL, type PostingException, type ReconciliationFinding } from '../../models/postingExceptionModels';

/** Columns of the posting exception list. */
export const EXCEPTION_COLUMNS = [
  { key: 'created', title: 'Received', width: 160, render: (_: unknown, e: PostingException) => formatDateTime(e.createdAt) },
  { key: 'event', title: 'Event', width: 220, render: (_: unknown, e: PostingException) => e.eventCode },
  { key: 'document', title: 'Document', render: (_: unknown, e: PostingException) => `${e.sourceDocumentId} · ${formatAccountingDate(e.documentDate)}` },
  { key: 'reason', title: 'Reason', width: 220, render: (_: unknown, e: PostingException) => <span title={e.message}>{REASON_LABEL[e.reasonCode] ?? e.reasonCode}</span> },
  { key: 'attempts', title: 'Attempts', width: 90, responsive: ['md' as const], render: (_: unknown, e: PostingException) => e.attempts },
  { key: 'branch', title: 'Branch', width: 110, responsive: ['lg' as const], render: (_: unknown, e: PostingException) => e.unitCode ?? '' },
  {
    key: 'status', title: 'Status', width: 140,
    render: (_: unknown, e: PostingException) => <Tag color={EXCEPTION_STATUS_VIEW[e.status].color}>{EXCEPTION_STATUS_VIEW[e.status].label}{e.journalNumber ? ` · ${e.journalNumber}` : ''}</Tag>,
  },
];

/** Columns of the reconciliation findings. */
export const FINDING_COLUMNS = [
  { key: 'kind', title: 'Finding', width: 200, render: (_: unknown, f: ReconciliationFinding) => <Tag color="warning">{f.kind}</Tag> },
  { key: 'document', title: 'Document', width: 180, render: (_: unknown, f: ReconciliationFinding) => f.sourceDocumentId ?? '' },
  { key: 'message', title: 'Details', render: (_: unknown, f: ReconciliationFinding) => f.message },
];
