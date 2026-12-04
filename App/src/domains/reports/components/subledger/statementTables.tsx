import { Alert, Descriptions, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatStatementAmount } from '../../models/reportFormat';
import type { PartyStatement, StatementAllocation, StatementTransaction } from '../../models/registerModels';
import { Amount, JournalLink } from '../registers/registerCells';
import { AgeingItems } from './ageingTable';

const money = (value: number) => <span className="tabular-nums">{formatStatementAmount(value)}</span>;

/** Party, range, opening, movements and closing (balances signed as the ledger shows them). */
export function StatementSummary({ statement }: { readonly statement: PartyStatement }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, sm: 2, lg: 4 }} items={[
      { key: 'party', label: 'Party', children: `${statement.partyCode} ${statement.partyName} (${statement.partyType})` },
      { key: 'range', label: 'Range', children: `${formatAccountingDate(statement.from)} – ${formatAccountingDate(statement.to)}` },
      { key: 'opening', label: 'Opening balance', children: money(statement.openingBalance) },
      { key: 'closing', label: 'Closing balance', children: <b>{money(statement.closingBalance)}</b> },
    ]} />
  );
}

type Line = StatementTransaction & { readonly marker?: string };

function transactionColumns(onOpen: (journalId: string) => void): ColumnsType<Line> {
  return [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, t) => (t.marker ? '' : formatAccountingDate(t.date)) },
    { key: 'journal', title: 'Journal', width: 150, render: (_: unknown, t) => (t.marker ? '' : <JournalLink number={t.journalNumber} journalId={t.journalId} onOpen={onOpen} />) },
    { key: 'type', title: 'Type', width: 110, responsive: ['md'], render: (_: unknown, t) => (t.marker ? '' : t.journalType) },
    { key: 'ref', title: 'Document', width: 130, responsive: ['md'], render: (_: unknown, t) => t.documentRef ?? '' },
    { key: 'description', title: 'Description', render: (_: unknown, t) => (t.marker ? <b>{t.marker}</b> : t.description) },
    { key: 'debit', title: 'Debit', width: 130, align: 'right', render: (_: unknown, t) => <Amount value={t.debit} /> },
    { key: 'credit', title: 'Credit', width: 130, align: 'right', render: (_: unknown, t) => <Amount value={t.credit} /> },
    { key: 'balance', title: 'Balance', width: 150, align: 'right', render: (_: unknown, t) => money(t.balance) },
  ];
}

const marker = (s: PartyStatement, label: string, balance: number, debit: number, credit: number): Line =>
  ({ date: s.from, journalId: label, journalNumber: '', journalType: '', documentRef: null, description: '', unitId: '', debit, credit, balance, marker: label });

/** Opening row, the transactions of the range with running balance, closing row with the range totals. */
export function StatementTransactions({ statement, onOpen }: { readonly statement: PartyStatement; readonly onOpen: (journalId: string) => void }) {
  const rows: Line[] = [marker(statement, 'Opening balance', statement.openingBalance, 0, 0), ...statement.transactions,
    marker(statement, 'Closing balance', statement.closingBalance, statement.totalDebit, statement.totalCredit)];
  return (
    <Table<Line> rowKey={(t, i) => `${t.journalId}-${i ?? 0}`} size="small" pagination={false} sticky scroll={{ x: 'max-content' }} columns={transactionColumns(onOpen)} dataSource={rows}
      rowClassName={(t) => (t.marker ? 'font-semibold' : '')} />
  );
}

const item = (number: string, ref: string | null) => [number, ref].filter((x) => x).join(' · ');

const allocationColumns: ColumnsType<StatementAllocation> = [
  { key: 'date', title: 'Date', render: (_: unknown, a) => formatAccountingDate(a.allocatedOn) },
  { key: 'debit', title: 'Debit item', render: (_: unknown, a) => item(a.debitJournalNumber, a.debitDocumentRef) },
  { key: 'credit', title: 'Credit item', render: (_: unknown, a) => item(a.creditJournalNumber, a.creditDocumentRef) },
  { key: 'source', title: 'Source', responsive: ['md'], render: (_: unknown, a) => a.source },
  { key: 'amount', title: 'Amount', align: 'right', render: (_: unknown, a) => money(a.amount) },
  { key: 'reversed', title: 'Status', render: (_: unknown, a) => (a.reversedOn ? <Tag color="red">Reversed {formatAccountingDate(a.reversedOn)}</Tag> : <Tag color="green">Active</Tag>) },
];

/** Allocations made in the range (Z1). */
export function StatementAllocations({ statement }: { readonly statement: PartyStatement }) {
  if (statement.allocations.length === 0) return <Typography.Text type="secondary">No allocations in this range.</Typography.Text>;
  return <Table<StatementAllocation> rowKey={(a) => a.id} size="small" pagination={false} columns={allocationColumns} dataSource={statement.allocations} scroll={{ x: 'max-content' }} />;
}

/** Open items at the end date with age and bucket; their total against the closing balance (flagged, never plugged). */
export function StatementOpenItems({ statement }: { readonly statement: PartyStatement }) {
  const check = statement.flagged
    ? <Alert type="error" showIcon message={`The closing balance differs from the open items by ${formatStatementAmount(statement.difference)}.`} />
    : <Alert type="success" showIcon message={`Open items ${formatStatementAmount(statement.openItemsTotal)} equal the closing balance.`} />;
  return (
    <div className="flex flex-col gap-2">
      {check}
      {statement.openItems.length > 0 && <AgeingItems items={statement.openItems} />}
    </div>
  );
}
