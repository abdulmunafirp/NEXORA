import { PaperClipOutlined } from '@ant-design/icons';
import { Tag } from 'antd';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { formatAmount } from '../../models/amountFormat';
import { JOURNAL_STATUS_VIEW } from '../../models/journalModels';
import type { VoucherListItem, VoucherType } from '../../models/voucherModels';

const STATUS_FILTER = [
  { label: 'Pending (submitted, under approval, approved)', value: 'pending' },
  ...Object.entries(JOURNAL_STATUS_VIEW).map(([value, view]) => ({ label: view.label, value })),
];

const BANK_TITLE: Readonly<Record<VoucherType, string>> = { Receipt: 'Received into', Payment: 'Paid from', Contra: 'From' };

/** Columns of a voucher tab (screen and export); keys match the server's sort and filter names. */
export function voucherColumns(type: VoucherType): readonly DataColumn<VoucherListItem>[] {
  return [
    {
      key: 'number', title: 'Number', value: (v) => v.number ?? v.draftNumber, sortable: true, width: 160,
      render: (v) => (v.number ? <b>{v.number}</b> : <span className="text-ink-muted">{v.draftNumber}</span>),
    },
    { key: 'journalDate', title: 'Date', value: (v) => v.journalDate, exportValue: (v) => formatAccountingDate(v.journalDate), render: (v) => formatAccountingDate(v.journalDate), sortable: true, width: 120 },
    {
      key: 'status', title: 'Status', value: (v) => v.status, exportValue: (v) => JOURNAL_STATUS_VIEW[v.status].label, sortable: true, width: 140,
      render: (v) => <Tag color={JOURNAL_STATUS_VIEW[v.status].color}>{JOURNAL_STATUS_VIEW[v.status].label}</Tag>, filterOptions: STATUS_FILTER,
    },
    { key: 'bank', title: BANK_TITLE[type], value: (v) => v.bankAccountName ?? '', width: 180 },
    type === 'Contra'
      ? { key: 'counter', title: 'To', value: (v) => v.counterBankAccountName ?? '', width: 180 }
      : { key: 'party', title: type === 'Receipt' ? 'Received from' : 'Paid to', value: (v) => v.partyName ?? v.payee ?? '', width: 200, ellipsis: true },
    { key: 'narration', title: 'Narration', value: (v) => v.narration, ellipsis: true, responsive: ['lg'] },
    {
      key: 'totalDebit', title: 'Amount', value: (v) => v.amount, exportValue: (v) => `${formatAmount(v.amount)} ${v.currencyCode}`, sortable: true, width: 150,
      render: (v) => <span className="tabular-nums">{formatAmount(v.amount)} <span className="text-ink-muted">{v.currencyCode}</span></span>,
    },
  {
    key: 'attachments', title: 'Files', value: (r) => r.attachmentCount ?? 0, exportValue: (r) => String(r.attachmentCount ?? 0), width: 60,
    render: (r) => (r.attachmentCount ? <span className="tabular-nums"><PaperClipOutlined /> {r.attachmentCount}</span> : null),
  },
    { key: 'createdBy', title: 'Created by', value: (v) => userLabel(v.createdByName), width: 150, responsive: ['xl'], ellipsis: true },
  ];
}
