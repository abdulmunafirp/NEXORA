import { Tag, Typography } from 'antd';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { formatAmount } from '../../models/amountFormat';
import { APPROVAL_STATUS_VIEW, type ApprovalInstance } from '../../models/approvalModels';

const amount = (a: ApprovalInstance) => `${formatAmount(a.amount)} ${a.currencyCode}`;
const level = (a: ApprovalInstance) => (a.levelCount === 0 ? '—' : `${Math.min(a.currentLevel, a.levelCount)} of ${a.levelCount}`);

/** Columns shared by both tabs: transaction (reference opens the journal), date, branch, amount, narration. */
const BASE_COLUMNS: readonly DataColumn<ApprovalInstance>[] = [
  {
    key: 'reference', title: 'Journal', value: (a) => a.summary.reference, sortable: true, searchable: true, width: 140,
    render: (a) => <Typography.Link>{a.summary.reference}</Typography.Link>,
  },
  { key: 'date', title: 'Date', value: (a) => a.summary.date, exportValue: (a) => formatAccountingDate(a.summary.date), render: (a) => formatAccountingDate(a.summary.date), sortable: true, width: 120 },
  { key: 'branch', title: 'Branch', value: (a) => a.unitCode ?? '', width: 130, responsive: ['md'] },
  { key: 'amount', title: 'Amount', value: (a) => a.amount, exportValue: amount, render: (a) => <span className="tabular-nums">{amount(a)}</span>, sortable: true, width: 170 },
  { key: 'description', title: 'Narration', value: (a) => a.summary.description, ellipsis: true, width: 280, responsive: ['lg'] },
  { key: 'initiator', title: 'Submitted by', value: (a) => a.initiatorName ?? '', sortable: true, searchable: true, width: 170, responsive: ['md'] },
];

/** Pending tab: the level waiting for the caller and since when. */
export const PENDING_COLUMNS: readonly DataColumn<ApprovalInstance>[] = [
  ...BASE_COLUMNS,
  { key: 'level', title: 'Level', value: level, render: (a) => <span>{level(a)} <span className="text-ink-muted">{a.pendingRoleName}</span></span>, width: 190 },
  { key: 'waiting', title: 'Waiting since', value: (a) => a.createdAt, exportValue: (a) => formatDateTime(a.createdAt), render: (a) => formatDateTime(a.createdAt), sortable: true, width: 170, responsive: ['md'] },
];

/** Decided tab: the instance's current status. */
export const DECIDED_COLUMNS: readonly DataColumn<ApprovalInstance>[] = [
  ...BASE_COLUMNS,
  {
    key: 'status', title: 'Status', value: (a) => a.status, exportValue: (a) => APPROVAL_STATUS_VIEW[a.status].label, width: 170,
    render: (a) => <Tag color={APPROVAL_STATUS_VIEW[a.status].color}>{APPROVAL_STATUS_VIEW[a.status].label}</Tag>,
  },
];
