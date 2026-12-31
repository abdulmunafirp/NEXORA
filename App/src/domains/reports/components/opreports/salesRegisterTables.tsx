import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { SalesDocumentRow, SalesLineRow, SalesRegister } from '../../models/operationalReportModels';
import { Totals } from '../registers/registerCells';
import { CategoryTotalsTable } from './categoryTotalsTable';
import { Money, PartyName } from './operationalCells';
import { taxSplit } from './operationalFormat';

const DOCUMENT_COLUMNS: ColumnsType<SalesDocumentRow> = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
  { key: 'number', title: 'Number', width: 170, render: (_: unknown, r) => <>{r.number}{r.type === 'Return' && <Tag color="orange" className="ml-1">Return</Tag>}</> },
  { key: 'party', title: 'Customer', render: (_: unknown, r) => <PartyName name={r.partyName} walkIn={r.isWalkIn} b2b={r.b2b} /> },
  { key: 'branch', title: 'Branch', width: 100, responsive: ['md'], render: (_: unknown, r) => r.unitCode ?? '' },
  { key: 'ref', title: 'Order / invoice', width: 150, responsive: ['lg'], render: (_: unknown, r) => r.orderNumber ?? r.originalDocumentNumber ?? '' },
  { key: 'pieces', title: 'Pieces', width: 80, align: 'right', render: (_: unknown, r) => r.pieces },
  { key: 'net', title: 'Net weight', width: 120, align: 'right', render: (_: unknown, r) => formatWeight(r.netWeight) },
  { key: 'taxable', title: 'Taxable', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.taxable} /> },
  { key: 'tax', title: 'Tax', width: 200, align: 'right', render: (_: unknown, r) => taxSplit(r) },
  { key: 'total', title: 'Total', width: 140, align: 'right', render: (_: unknown, r) => <Money value={r.total} /> },
  { key: 'tenders', title: 'Tenders', width: 220, responsive: ['xl'], render: (_: unknown, r) => r.tenderSummary ?? '' },
];

const LINE_COLUMNS: ColumnsType<SalesLineRow> = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, r) => formatAccountingDate(r.date) },
  { key: 'number', title: 'Number', width: 170, render: (_: unknown, r) => `${r.number} / ${r.lineNo}` },
  { key: 'item', title: 'Item', render: (_: unknown, r) => [r.tagNumber, r.description].filter(Boolean).join(' – ') },
  { key: 'category', title: 'Category', width: 150, render: (_: unknown, r) => [categoryPath({ name: r.categoryCode, mainCategoryName: r.mainCategoryName }), r.purityCode].filter(Boolean).join(' ') },
  { key: 'hsn', title: 'HSN / rate', width: 120, responsive: ['md'], render: (_: unknown, r) => `${r.hsnCode ?? ''} @ ${r.taxRatePercent}%` },
  { key: 'net', title: 'Net weight', width: 120, align: 'right', render: (_: unknown, r) => formatWeight(r.netWeight) },
  { key: 'rate', title: 'Rate / g', width: 110, align: 'right', responsive: ['lg'], render: (_: unknown, r) => (r.ratePerGram === null ? '' : <Money value={r.ratePerGram} />) },
  { key: 'taxable', title: 'Taxable', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.taxable} /> },
  { key: 'tax', title: 'Tax', width: 200, align: 'right', render: (_: unknown, r) => taxSplit({ ...r, utgst: 0 }) },
  { key: 'value', title: 'Line value', width: 140, align: 'right', render: (_: unknown, r) => <Money value={r.lineValue} /> },
];

interface TableProps {
  readonly register: SalesRegister;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
}

function RegisterTotals({ register }: { readonly register: SalesRegister }) {
  const t = register.totals;
  return (
    <Totals items={[{ title: 'Documents', value: t.documents, count: true }, { title: 'Net weight (g)', value: t.netWeight }, { title: 'Taxable', value: t.taxable },
      { title: 'Tax', value: t.tax }, { title: 'Total', value: t.total }]} />
  );
}

/** Sales documents (or lines) of the range with the totals of the whole filtered set (returns negative). */
export function SalesRegisterTable({ register, loading, page, onPage }: TableProps) {
  const paged = register.level === 'line' ? register.lines : register.documents;
  const pagination = { current: page, pageSize: LEDGER_PAGE_SIZE, total: paged?.totalCount ?? 0, showSizeChanger: false, onChange: onPage };
  return (
    <>
      <RegisterTotals register={register} />
      {register.level === 'line'
        ? <Table<SalesLineRow> rowKey={(r) => `${r.documentId}-${r.lineNo}`} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={LINE_COLUMNS}
            dataSource={register.lines?.items ?? []} pagination={{ ...pagination, showTotal: (n) => `${n} lines` }} />
        : <Table<SalesDocumentRow> rowKey={(r) => r.documentId} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={DOCUMENT_COLUMNS}
            dataSource={register.documents?.items ?? []} pagination={{ ...pagination, showTotal: (n) => `${n} documents` }} />}
      <CategoryTotalsTable totals={register.categoryTotals} note="Sums of the matching lines; document round-off is not included." />
    </>
  );
}
