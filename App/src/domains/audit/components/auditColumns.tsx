import type { DataColumn } from '@/shared/components/data-table';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { AUDIT_CATEGORIES, AUDIT_OUTCOMES, userLabel, type AuditRecordSummary } from '../models/auditModels';
import { OutcomeTag, ShortId, UserCell } from './AuditCells';

const toOptions = (values: readonly string[]) => values.map((value) => ({ label: value, value }));

/** Columns of the audit search (screen and export); sortable keys and the category/outcome filters are API parameter names. */
export const AUDIT_COLUMNS: readonly DataColumn<AuditRecordSummary>[] = [
  { key: 'occurredAt', title: 'When', value: (r) => r.occurredAt, exportValue: (r) => formatDateTime(r.occurredAt), render: (r) => formatDateTime(r.occurredAt), sortable: true, width: 180 },
  { key: 'action', title: 'Action', value: (r) => r.action, sortable: true, width: 230 },
  { key: 'outcome', title: 'Outcome', value: (r) => r.outcome, sortable: true, width: 120, filterOptions: toOptions(AUDIT_OUTCOMES), render: (r) => <OutcomeTag outcome={r.outcome} /> },
  { key: 'summary', title: 'Summary', value: (r) => r.summary, ellipsis: true, width: 280 },
  { key: 'category', title: 'Category', value: (r) => r.category, sortable: true, width: 160, responsive: ['lg'], filterOptions: toOptions(AUDIT_CATEGORIES) },
  { key: 'user', title: 'User', value: (r) => r.username, exportValue: (r) => userLabel(r), sortable: true, width: 170, responsive: ['md'], render: (r) => <UserCell record={r} /> },
  { key: 'entityType', title: 'Entity', value: (r) => r.entityType, sortable: true, width: 150, responsive: ['xl'] },
  { key: 'entityId', title: 'Entity id', value: (r) => r.entityId, width: 120, responsive: ['xl'], render: (r) => <ShortId value={r.entityId} /> },
];
