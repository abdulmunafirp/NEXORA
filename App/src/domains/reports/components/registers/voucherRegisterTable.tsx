import { Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { VoucherRegister, VoucherRow, VoucherTotal } from '../../models/registerModels';
import { Amount, JournalLink, RegisterStatus, Totals } from './registerCells';

const instrument = (r: VoucherRow) => [r.instrumentNo, r.instrumentDate ? formatAccountingDate(r.instrumentDate) : null].filter((x) => x).join(' · ');

function columns(onOpen: (journalId: string) => void): ColumnsType<VoucherRow> {
  return [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
    { key: 'number', title: 'Number', width: 150, render: (_: unknown, r) => <JournalLink number={r.number} journalId={r.journalId} onOpen={onOpen} /> },
    { key: 'type', title: 'Type', width: 100, render: (_: unknown, r) => r.type },
    { key: 'mode', title: 'Mode', width: 80, responsive: ['md'], render: (_: unknown, r) => r.mode ?? '' },
    { key: 'account', title: 'Bank / cash account', width: 200, render: (_: unknown, r) => r.bankAccountName ?? '' },
    { key: 'counter', title: 'Counter account', width: 200, responsive: ['lg'], render: (_: unknown, r) => r.counterBankAccountName ?? '' },
    { key: 'instrument', title: 'Instrument', width: 170, responsive: ['lg'], render: (_: unknown, r) => instrument(r) },
    { key: 'payee', title: 'Payee', width: 150, responsive: ['lg'], render: (_: unknown, r) => r.payee ?? '' },
    { key: 'party', title: 'Party', width: 180, responsive: ['md'], render: (_: unknown, r) => r.partyName ?? '' },
    { key: 'narration', title: 'Narration', responsive: ['xl'], render: (_: unknown, r) => r.narration ?? '' },
    { key: 'status', title: 'Status', width: 170, render: (_: unknown, r) => <RegisterStatus status={r.status} reversedByNumber={r.reversedByNumber} /> },
    { key: 'amount', title: 'Amount', width: 140, align: 'right', render: (_: unknown, r) => <Amount value={r.amount} /> },
  ];
}

const totalColumns: ColumnsType<VoucherTotal> = [
  { key: 'account', title: 'Bank / cash account', render: (_: unknown, t) => t.bankAccountName ?? 'No account' },
  { key: 'type', title: 'Type', render: (_: unknown, t) => t.type },
  { key: 'count', title: 'Vouchers', align: 'right', render: (_: unknown, t) => t.count },
  { key: 'amount', title: 'Amount', align: 'right', render: (_: unknown, t) => <Amount value={t.amount} /> },
];

/** Totals per bank / cash account and voucher type with the receipts and payments of the range. */
export function VoucherTotals({ register }: { readonly register: VoucherRegister }) {
  return (
    <div className="flex flex-col gap-3">
      <Totals items={[{ title: 'Vouchers', value: register.vouchers.totalCount, count: true }, { title: 'Receipts', value: register.totalReceipts }, { title: 'Payments', value: register.totalPayments }]} />
      <Table<VoucherTotal> rowKey={(t) => `${t.bankAccountId ?? '-'}-${t.type}`} size="small" pagination={false} columns={totalColumns} dataSource={register.totals} scroll={{ x: 'max-content' }} />
    </div>
  );
}

interface VoucherRegisterTableProps {
  readonly register: VoucherRegister;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
  readonly onOpen: (journalId: string) => void;
}

/** Receipt, payment and contra vouchers of the range (paged). */
export function VoucherRegisterTable({ register, loading, page, onPage, onOpen }: VoucherRegisterTableProps) {
  return (
    <Table<VoucherRow> rowKey={(r) => r.journalId} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={columns(onOpen)} dataSource={register.vouchers.items}
      pagination={{ current: page, pageSize: LEDGER_PAGE_SIZE, total: register.vouchers.totalCount, showSizeChanger: false, onChange: onPage, showTotal: (t) => `${t} vouchers` }} />
  );
}
