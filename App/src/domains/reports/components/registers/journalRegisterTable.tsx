import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { JournalRegister, RegisterRow } from '../../models/registerModels';
import { Amount, JournalLink, RegisterStatus, Totals } from './registerCells';

/** "Module / document type" of a journal's source. */
const sourceText = (r: RegisterRow) => (r.sourceDocumentType ? `${r.sourceModule} / ${r.sourceDocumentType}` : r.sourceModule);

function columns(onOpen: (journalId: string) => void): ColumnsType<RegisterRow> {
  return [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
    { key: 'number', title: 'Number', width: 150, render: (_: unknown, r) => <JournalLink number={r.number} journalId={r.journalId} onOpen={onOpen} /> },
    { key: 'type', title: 'Type', width: 130, render: (_: unknown, r) => <>{r.type}{r.journalClass !== 'Regular' && <Tag className="ml-1">{r.journalClass}</Tag>}</> },
    { key: 'narration', title: 'Narration', render: (_: unknown, r) => r.narration ?? '' },
    { key: 'branch', title: 'Branch', width: 100, responsive: ['md'], render: (_: unknown, r) => r.headerUnitCode ?? '' },
    { key: 'source', title: 'Source', width: 150, responsive: ['lg'], render: (_: unknown, r) => sourceText(r) },
    { key: 'posted', title: 'Posted by', width: 150, responsive: ['lg'], render: (_: unknown, r) => r.postedBy ?? '' },
    { key: 'status', title: 'Status', width: 200, render: (_: unknown, r) => <RegisterStatus status={r.status} reversedByNumber={r.reversedByNumber} reversedOn={r.reversedOn} /> },
    { key: 'reversal', title: 'Reverses', width: 130, responsive: ['lg'], render: (_: unknown, r) => r.reversalOfNumber ?? '' },
    { key: 'debit', title: 'Debit', width: 130, align: 'right', render: (_: unknown, r) => <Amount value={r.debit} /> },
    { key: 'credit', title: 'Credit', width: 130, align: 'right', render: (_: unknown, r) => <Amount value={r.credit} /> },
  ];
}

interface JournalRegisterTableProps {
  readonly register: JournalRegister;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
  readonly onOpen: (journalId: string) => void;
}

/** Posted journals of the range in date / number order with the totals of the whole filtered range. */
export function JournalRegisterTable({ register, loading, page, onPage, onOpen }: JournalRegisterTableProps) {
  const total = register.journals.totalCount;
  return (
    <>
      <Totals items={[{ title: 'Journals', value: total, count: true }, { title: 'Total debit', value: register.totalDebit }, { title: 'Total credit', value: register.totalCredit }]} />
      <Table<RegisterRow> rowKey={(r) => r.journalId} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={columns(onOpen)} dataSource={register.journals.items}
        pagination={{ current: page, pageSize: LEDGER_PAGE_SIZE, total, showSizeChanger: false, onChange: onPage, showTotal: (t) => `${t} journals` }} />
    </>
  );
}
