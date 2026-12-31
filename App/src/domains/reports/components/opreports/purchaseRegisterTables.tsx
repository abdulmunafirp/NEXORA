import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { PurchaseDocumentRow, PurchaseLineRow, PurchaseRegister } from '../../models/operationalReportModels';
import { Totals } from '../registers/registerCells';
import { CategoryTotalsTable } from './categoryTotalsTable';
import { Money } from './operationalCells';

const weight = (value: number | null) => (value === null ? '' : formatWeight(value));

const DOCUMENT_COLUMNS: ColumnsType<PurchaseDocumentRow> = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
  { key: 'number', title: 'Number', width: 170, render: (_: unknown, r) => <>{r.number}{r.type === 'Return' && <Tag color="orange" className="ml-1">Return</Tag>}</> },
  { key: 'party', title: 'Supplier', render: (_: unknown, r) => r.partyName },
  { key: 'bill', title: 'Supplier bill no.', width: 150, render: (_: unknown, r) => r.supplierBillNo ?? r.originalDocumentNumber ?? '' },
  { key: 'branch', title: 'Branch', width: 100, responsive: ['md'], render: (_: unknown, r) => r.unitCode ?? '' },
  { key: 'treatment', title: 'Tax treatment', width: 140, responsive: ['lg'], render: (_: unknown, r) => `${r.taxTreatment}${r.interState ? ' · inter-state' : ''}` },
  { key: 'fine', title: 'Fine weight', width: 120, align: 'right', render: (_: unknown, r) => weight(r.fineWeight) },
  { key: 'taxable', title: 'Taxable', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.taxable} /> },
  { key: 'tax', title: 'Tax', width: 120, align: 'right', render: (_: unknown, r) => <Money value={r.tax} /> },
  { key: 'total', title: 'Total', width: 140, align: 'right', render: (_: unknown, r) => <Money value={r.total} /> },
];

const LINE_COLUMNS: ColumnsType<PurchaseLineRow> = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
  { key: 'number', title: 'Number', width: 170, render: (_: unknown, r) => `${r.number} / ${r.lineNo}` },
  { key: 'kind', title: 'Kind', width: 100, render: (_: unknown, r) => <Tag>{r.lineKind}</Tag> },
  { key: 'item', title: 'Item', render: (_: unknown, r) => `${categoryPath({ name: r.categoryCode, mainCategoryName: r.mainCategoryName })} – ${r.description}` },
  { key: 'hsn', title: 'HSN / rate', width: 120, responsive: ['md'], render: (_: unknown, r) => (r.taxRatePercent === null ? r.hsnCode ?? '' : `${r.hsnCode ?? ''} @ ${r.taxRatePercent}%`) },
  { key: 'gross', title: 'Gross weight', width: 120, align: 'right', render: (_: unknown, r) => weight(r.grossWeight) },
  { key: 'fine', title: 'Fine weight', width: 120, align: 'right', responsive: ['lg'], render: (_: unknown, r) => weight(r.fineWeight) },
  { key: 'amount', title: 'Amount', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.amount} /> },
  { key: 'tax', title: 'Tax', width: 120, align: 'right', render: (_: unknown, r) => <Money value={r.tax} /> },
];

interface TableProps {
  readonly register: PurchaseRegister;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
}

/** Supplier bills and purchase returns (or their lines) with the totals of the whole filtered set (returns negative). */
export function PurchaseRegisterTable({ register, loading, page, onPage }: TableProps) {
  const t = register.totals;
  const paged = register.level === 'line' ? register.lines : register.documents;
  const pagination = { current: page, pageSize: LEDGER_PAGE_SIZE, total: paged?.totalCount ?? 0, showSizeChanger: false, onChange: onPage };
  return (
    <>
      <Totals items={[{ title: 'Documents', value: t.documents, count: true }, { title: 'Taxable', value: t.taxable }, { title: 'Tax', value: t.tax }, { title: 'Total', value: t.total }]} />
      {register.level === 'line'
        ? <Table<PurchaseLineRow> rowKey={(r) => `${r.documentId}-${r.lineNo}`} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={LINE_COLUMNS}
            dataSource={register.lines?.items ?? []} pagination={{ ...pagination, showTotal: (n) => `${n} lines` }} />
        : <Table<PurchaseDocumentRow> rowKey={(r) => r.documentId} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={DOCUMENT_COLUMNS}
            dataSource={register.documents?.items ?? []} pagination={{ ...pagination, showTotal: (n) => `${n} documents` }} />}
      <CategoryTotalsTable totals={register.categoryTotals} note="Sums of the matching lines; document round-off is not included." />
    </>
  );
}
