import { Descriptions, Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { StockBalance, StockLedger, StockLedgerRow } from '../../models/stockReportModels';
import { Signed, StockValue, Weight } from './stockCells';

const route = (r: StockLedgerRow) => [r.fromLocationCode ?? (r.fromLocationId ? '…' : ''), r.toLocationCode ?? (r.toLocationId ? '…' : '')].filter(Boolean).join(' → ');

function columns(costHidden: boolean): ColumnsType<StockLedgerRow> {
  const base: ColumnsType<StockLedgerRow> = [
    { key: 'date', title: 'Date', width: 105, render: (_: unknown, r) => formatAccountingDate(r.date) },
    { key: 'doc', title: 'Document', width: 180, render: (_: unknown, r) => `${r.documentType} ${r.documentNumber}` },
    { key: 'type', title: 'Movement', width: 120, render: (_: unknown, r) => r.movementType },
    { key: 'item', title: 'Tag / lot', width: 120, render: (_: unknown, r) => r.tagNumber ?? r.lotNumber },
    { key: 'cat', title: 'Category', width: 150, responsive: ['lg'], render: (_: unknown, r) => categoryPath({ name: r.categoryCode ?? '', mainCategoryName: r.mainCategoryName }) },
    { key: 'purity', title: 'Purity', width: 80, render: (_: unknown, r) => r.purityCode },
    { key: 'route', title: 'From → to', width: 170, responsive: ['md'], render: (_: unknown, r) => route(r) },
    { key: 'pieces', title: 'Pieces', width: 80, align: 'right', render: (_: unknown, r) => <Signed value={r.pieces} weight={false} /> },
    { key: 'net', title: 'Net', width: 120, align: 'right', render: (_: unknown, r) => <Signed value={r.netWeight} /> },
    { key: 'fine', title: 'Fine', width: 120, align: 'right', render: (_: unknown, r) => <Signed value={r.fineWeight} /> },
    { key: 'rnet', title: 'Running net', width: 130, align: 'right', render: (_: unknown, r) => <Weight value={r.runningNet} /> },
    { key: 'rfine', title: 'Running fine', width: 130, align: 'right', render: (_: unknown, r) => <Weight value={r.runningFine} /> },
  ];
  if (costHidden) return base;
  return [...base, { key: 'value', title: 'Value', width: 130, align: 'right', render: (_: unknown, r) => <StockValue value={r.value} /> },
    { key: 'rvalue', title: 'Running value', width: 140, align: 'right', render: (_: unknown, r) => <StockValue value={r.runningValue} /> }];
}

function Balance({ label, balance, costHidden }: { readonly label: string; readonly balance: StockBalance; readonly costHidden: boolean }) {
  return (
    <Descriptions size="small" column={{ xs: 2, md: 5 }} title={label}>
      <Descriptions.Item label="Pieces">{balance.pieces}</Descriptions.Item>
      <Descriptions.Item label="Gross"><Weight value={balance.grossWeight} /></Descriptions.Item>
      <Descriptions.Item label="Net"><Weight value={balance.netWeight} /></Descriptions.Item>
      <Descriptions.Item label="Fine"><Weight value={balance.fineWeight} /></Descriptions.Item>
      {!costHidden && <Descriptions.Item label="Value"><StockValue value={balance.value} /></Descriptions.Item>}
    </Descriptions>
  );
}

interface Props {
  readonly ledger: StockLedger;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
}

/** Opening, the legs into (+) and out of (−) the selection with running balances, closing. */
export function StockLedgerTable({ ledger, loading, page, onPage }: Props) {
  const hidden = ledger.meta.costHidden;
  return (
    <div className="flex flex-col gap-4">
      <Balance label="Opening" balance={ledger.opening} costHidden={hidden} />
      <Table<StockLedgerRow> rowKey={(r) => `${r.movementId}:${r.direction}`} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={columns(hidden)}
        dataSource={[...ledger.rows.items]}
        pagination={{ current: page, pageSize: LEDGER_PAGE_SIZE, total: ledger.rows.totalCount, showSizeChanger: false, onChange: onPage, showTotal: (n) => `${n} movements` }} />
      <Balance label="Closing" balance={ledger.closing} costHidden={hidden} />
    </div>
  );
}
