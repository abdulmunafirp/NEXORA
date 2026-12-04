import { Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatBalance, formatSideAmount } from '../../models/reportFormat';
import { LEDGER_PAGE_SIZE, type LedgerReport, type LedgerReportAccount, type LedgerReportLine } from '../../models/reportModels';

const amount = (value: number) => <span className="tabular-nums">{formatSideAmount(value)}</span>;

/** Line columns; the journal number opens the journal (W3). */
function lineColumns(accounts: readonly LedgerReportAccount[], showAccount: boolean, onOpenJournal: (journalId: string) => void): ColumnsType<LedgerReportLine> {
  const code = (id: string) => accounts.find((a) => a.id === id)?.code ?? '';
  return [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, l) => formatAccountingDate(l.postingDate) },
    ...(showAccount ? [{ key: 'account', title: 'Account', width: 110, render: (_: unknown, l: LedgerReportLine) => code(l.accountId) }] : []),
    { key: 'journal', title: 'Journal', width: 160, render: (_: unknown, l) => <Typography.Link onClick={() => onOpenJournal(l.journalId)}>{l.journalNumber}</Typography.Link> },
    { key: 'type', title: 'Type', width: 120, responsive: ['lg'], render: (_: unknown, l) => <>{l.journalType}{l.journalClass !== 'Regular' && <Tag className="ml-1">{l.journalClass}</Tag>}</> },
    { key: 'description', title: 'Description', render: (_: unknown, l) => l.description },
    { key: 'party', title: 'Party', width: 160, responsive: ['md'], render: (_: unknown, l) => l.partyName ?? '' },
    { key: 'ref', title: 'Document', width: 120, responsive: ['lg'], render: (_: unknown, l) => l.documentRef ?? '' },
    { key: 'branch', title: 'Branch', width: 100, responsive: ['md'], render: (_: unknown, l) => l.unitCode ?? '' },
    { key: 'debit', title: 'Debit', width: 130, align: 'right', render: (_: unknown, l) => amount(l.debit) },
    { key: 'credit', title: 'Credit', width: 130, align: 'right', render: (_: unknown, l) => amount(l.credit) },
    { key: 'balance', title: 'Balance', width: 160, align: 'right', render: (_: unknown, l) => <span className="tabular-nums">{formatBalance(l.runningBalance)}</span> },
  ];
}

interface LedgerLinesProps {
  readonly ledger: LedgerReport;
  readonly showAccount: boolean;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
  readonly onOpenJournal: (journalId: string) => void;
}

/** Paged lines with the running balance. */
export function LedgerLines({ ledger, showAccount, loading, page, onPage, onOpenJournal }: LedgerLinesProps) {
  return (
    <Table<LedgerReportLine> rowKey={(l) => `${l.journalId}-${l.lineNo}-${l.accountId}`} size="small" sticky scroll={{ x: 'max-content' }} loading={loading}
      columns={lineColumns(ledger.accounts, showAccount, onOpenJournal)} dataSource={ledger.lines.items}
      pagination={{ current: page, pageSize: LEDGER_PAGE_SIZE, total: ledger.lines.totalCount, showSizeChanger: false, onChange: onPage, showTotal: (t) => `${t} lines` }} />
  );
}

/** Opening, range totals and closing of every account of the answer. */
export function LedgerAccounts({ accounts }: { readonly accounts: readonly LedgerReportAccount[] }) {
  const cols: ColumnsType<LedgerReportAccount> = [
    { key: 'account', title: 'Account', render: (_: unknown, a) => <>{a.code} {a.name}{a.isUnsynchronised && <Tag className="ml-2">not synchronised</Tag>}</> },
    { key: 'opening', title: 'Opening', align: 'right', render: (_: unknown, a) => formatBalance(a.openingBalance) },
    { key: 'debit', title: 'Debit', align: 'right', render: (_: unknown, a) => amount(a.totalDebit) },
    { key: 'credit', title: 'Credit', align: 'right', render: (_: unknown, a) => amount(a.totalCredit) },
    { key: 'closing', title: 'Closing', align: 'right', render: (_: unknown, a) => <b>{formatBalance(a.closingBalance)}</b> },
  ];
  return <Table<LedgerReportAccount> rowKey={(a) => a.id} size="small" pagination={accounts.length > 10 ? { pageSize: 10, showSizeChanger: false } : false} columns={cols} dataSource={accounts} scroll={{ x: 'max-content' }} />;
}
