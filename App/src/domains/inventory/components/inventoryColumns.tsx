import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import {
  CATEGORY_KINDS, LOCATION_TYPES, RATE_MODES, formatPercent, formatRate, labelOf, type BoardRate, type Category, type Design, type Location, type MainCategory,
  type Metal, type Option, type Purity, type Warehouse,
} from '../models/inventoryModels';

const filterOf = (options: readonly Option[]) => options.map((o) => ({ label: o.label, value: o.value }));
const code = <T,>(value: (row: T) => string, width = 130): DataColumn<T> => ({ key: 'code', title: 'Code', value, sortable: true, searchable: true, width, render: (r) => <b>{value(r)}</b> });
const weight = (min: number | null, max: number | null) => (min === null && max === null ? '' : `${min ?? '–'} – ${max ?? '–'} g`);

export const METAL_COLUMNS: readonly DataColumn<Metal>[] = [
  code((m) => m.code, 110),
  { key: 'name', title: 'Name', value: (m) => m.name, sortable: true, searchable: true },
  { key: 'purities', title: 'Purities', value: (m) => m.purities.map((p) => p.code).join(', '), searchable: true },
  activeColumn<Metal>(),
];

export const PURITY_COLUMNS: readonly DataColumn<Purity>[] = [
  code((p) => p.code, 110),
  { key: 'name', title: 'Name', value: (p) => p.name, sortable: true, searchable: true },
  { key: 'purityPercent', title: 'Purity', value: (p) => p.purityPercent, sortable: true, width: 110, render: (p) => <span className="tabular-nums">{formatPercent(p.purityPercent)}</span>, exportValue: (p) => formatPercent(p.purityPercent) },
  { key: 'isRateBasis', title: 'Rate basis', value: (p) => (p.isRateBasis ? 'Yes' : 'No'), width: 110, render: (p) => (p.isRateBasis ? <Tag color="gold">Basis</Tag> : null) },
  { key: 'rateMode', title: 'Rate', value: (p) => p.rateMode, width: 190, filterOptions: filterOf(RATE_MODES), exportValue: (p) => labelOf(RATE_MODES, p.rateMode), render: (p) => labelOf(RATE_MODES, p.rateMode) },
  { key: 'sortOrder', title: 'Order', value: (p) => p.sortOrder, sortable: true, width: 90, responsive: ['lg'] },
  activeColumn<Purity>(),
];

const making = (c: Category) => (c.makingBasis === 'PercentOfMetal' ? formatPercent(c.makingValue) : `${formatRate(c.makingValue)} ${c.makingBasis === 'PerGram' ? '/ g' : '/ piece'}`);

export const MAIN_CATEGORY_COLUMNS: readonly DataColumn<MainCategory>[] = [
  code((c) => c.code, 160),
  { key: 'name', title: 'Name', value: (c) => c.name, sortable: true, searchable: true },
  { key: 'subcategories', title: 'Subcategories', value: (c) => c.subcategories, sortable: true, width: 140 },
  { key: 'sortOrder', title: 'Order', value: (c) => c.sortOrder, sortable: true, width: 90, responsive: ['md'] },
  activeColumn<MainCategory>(),
];

export const CATEGORY_COLUMNS: readonly DataColumn<Category>[] = [
  { key: 'mainCategory', title: 'Main category', value: (c) => c.mainCategoryName ?? '', sortable: true, searchable: true, width: 160, render: (c) => c.mainCategoryName ?? <span className="text-ink-muted">Not grouped</span> },
  code((c) => c.code),
  { key: 'name', title: 'Name', value: (c) => c.name, sortable: true, searchable: true },
  { key: 'kind', title: 'Kind', value: (c) => c.kind, width: 120, filterOptions: filterOf(CATEGORY_KINDS), render: (c) => <Tag>{c.kind}</Tag> },
  { key: 'purity', title: 'Metal / purity', value: (c) => [c.metalCode, c.purityCode].filter(Boolean).join(' '), width: 140, responsive: ['md'] },
  { key: 'making', title: 'Making', value: (c) => c.makingValue, width: 150, render: making, exportValue: making, responsive: ['lg'] },
  { key: 'wastagePercent', title: 'Wastage', value: (c) => c.wastagePercent, width: 100, exportValue: (c) => formatPercent(c.wastagePercent), render: (c) => formatPercent(c.wastagePercent), responsive: ['lg'] },
  { key: 'hsnCode', title: 'HSN / SAC', value: (c) => c.hsnCode ?? '', searchable: true, width: 110, render: (c) => c.hsnCode ?? <span className="text-ink-muted">Not set</span> },
  activeColumn<Category>(),
];

export const DESIGN_COLUMNS: readonly DataColumn<Design>[] = [
  code((d) => d.code, 140),
  { key: 'name', title: 'Name', value: (d) => d.name, sortable: true, searchable: true },
  { key: 'category', title: 'Category', value: (d) => categoryPath({ name: d.categoryName ?? d.categoryCode ?? '', mainCategoryName: d.mainCategoryName }), sortable: true, searchable: true, width: 220 },
  { key: 'weight', title: 'Est. net weight', value: (d) => d.estNetWeightMin, width: 150, render: (d) => weight(d.estNetWeightMin, d.estNetWeightMax), exportValue: (d) => weight(d.estNetWeightMin, d.estNetWeightMax), responsive: ['md'] },
  activeColumn<Design>(),
];

export const WAREHOUSE_COLUMNS: readonly DataColumn<Warehouse>[] = [
  code((w) => w.code),
  { key: 'name', title: 'Name', value: (w) => w.name, sortable: true, searchable: true },
  { key: 'unit', title: 'Company / branch', value: (w) => `${w.unitCode ?? ''} ${w.unitName ?? ''}`.trim(), sortable: true, searchable: true },
  activeColumn<Warehouse>(),
];

export const LOCATION_COLUMNS: readonly DataColumn<Location>[] = [
  code((l) => l.code),
  { key: 'name', title: 'Name', value: (l) => l.name, sortable: true, searchable: true },
  { key: 'warehouse', title: 'Warehouse', value: (l) => l.warehouseCode ?? '', sortable: true, searchable: true, width: 140 },
  { key: 'type', title: 'Type', value: (l) => l.type, width: 160, filterOptions: filterOf(LOCATION_TYPES), render: (l) => labelOf(LOCATION_TYPES, l.type), exportValue: (l) => labelOf(LOCATION_TYPES, l.type) },
  { key: 'party', title: 'Karigar', value: (l) => l.partyName ?? '', searchable: true, responsive: ['md'] },
  activeColumn<Location>(),
];

const STATUS_COLORS: Readonly<Record<string, string>> = { Active: 'green', PendingApproval: 'gold', Rejected: 'red' };
const statusLabel = (status: string) => (status === 'PendingApproval' ? 'Pending approval' : status);

export const RATE_HISTORY_COLUMNS: readonly DataColumn<BoardRate>[] = [
  { key: 'rateDate', title: 'Date', value: (r) => r.rateDate, sortable: true, width: 120, render: (r) => formatAccountingDate(r.rateDate), exportValue: (r) => formatAccountingDate(r.rateDate) },
  { key: 'effectiveAt', title: 'In force from', value: (r) => r.effectiveAt, sortable: true, width: 170, render: (r) => formatDateTime(r.effectiveAt), exportValue: (r) => formatDateTime(r.effectiveAt) },
  { key: 'purity', title: 'Purity', value: (r) => `${r.metalCode ?? ''} ${r.purityCode ?? ''}`.trim(), sortable: true, searchable: true, width: 130 },
  { key: 'ratePerGram', title: 'Rate / g', value: (r) => r.ratePerGram, sortable: true, width: 140, render: (r) => <span className="tabular-nums">{formatRate(r.ratePerGram)}</span>, exportValue: (r) => formatRate(r.ratePerGram) },
  { key: 'source', title: 'Source', value: (r) => r.source, width: 110, filterOptions: [{ label: 'Entered', value: 'Manual' }, { label: 'Derived', value: 'Derived' }], render: (r) => (r.source === 'Manual' ? 'Entered' : 'Derived') },
  { key: 'status', title: 'Status', value: (r) => r.status, width: 150, render: (r) => <Tag color={STATUS_COLORS[r.status] ?? 'default'}>{statusLabel(r.status)}</Tag>, exportValue: (r) => statusLabel(r.status) },
  { key: 'createdBy', title: 'Entered by', value: (r) => r.createdBy ?? '', searchable: true, responsive: ['lg'] },
  { key: 'note', title: 'Note', value: (r) => r.note ?? '', searchable: true, responsive: ['xl'] },
];
