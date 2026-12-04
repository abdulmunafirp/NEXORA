import { PaperClipOutlined } from '@ant-design/icons';
import { Tag } from 'antd';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { formatAmount } from '../../models/amountFormat';
import { JOURNAL_STATUS_VIEW, type JournalListItem } from '../../models/journalModels';

const STATUS_FILTER = [
  { label: 'Pending (submitted, under approval, approved)', value: 'pending' },
  ...Object.entries(JOURNAL_STATUS_VIEW).map(([value, view]) => ({ label: view.label, value })),
];

/** Columns of the journal list (screen and export); keys match the server's sort and filter names. */
export const JOURNAL_COLUMNS: readonly DataColumn<JournalListItem>[] = [
  {
    key: 'number', title: 'Number', value: (j) => j.number ?? j.draftNumber, sortable: true, width: 150,
    render: (j) => (j.number ? <b>{j.number}</b> : <span className="text-ink-muted">{j.draftNumber}</span>),
  },
  { key: 'journalDate', title: 'Date', value: (j) => j.journalDate, exportValue: (j) => formatAccountingDate(j.journalDate), render: (j) => formatAccountingDate(j.journalDate), sortable: true, width: 120 },
  {
    key: 'status', title: 'Status', value: (j) => j.status, exportValue: (j) => JOURNAL_STATUS_VIEW[j.status].label, sortable: true, width: 140,
    render: (j) => <Tag color={JOURNAL_STATUS_VIEW[j.status].color}>{JOURNAL_STATUS_VIEW[j.status].label}</Tag>, filterOptions: STATUS_FILTER,
  },
  {
    key: 'attachments', title: 'Files', value: (r) => r.attachmentCount ?? 0, exportValue: (r) => String(r.attachmentCount ?? 0), width: 60,
    render: (r) => (r.attachmentCount ? <span className="tabular-nums"><PaperClipOutlined /> {r.attachmentCount}</span> : null),
  },
  { key: 'unit', title: 'Branch', value: (j) => j.unitCode ?? '', width: 140, responsive: ['md'] },
  { key: 'narration', title: 'Narration', value: (j) => j.narration, ellipsis: true },
  { key: 'createdBy', title: 'Created by', value: (j) => userLabel(j.createdByName), width: 160, responsive: ['lg'], ellipsis: true },
  {
    key: 'totalDebit', title: 'Amount', value: (j) => j.totalDebit, exportValue: (j) => `${formatAmount(j.totalDebit)} ${j.currencyCode}`, sortable: true, width: 160,
    render: (j) => <span className="tabular-nums">{formatAmount(j.totalDebit)} <span className="text-ink-muted">{j.currencyCode}</span></span>,
  },
];
