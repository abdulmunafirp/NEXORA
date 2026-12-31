import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { HSN_KINDS, TAX_CODE_KINDS, TAX_TREATMENTS, formatRate, type HsnCode, type TaxCode, type TaxRegion, type TaxRegistration } from '../../models/taxModels';

const treatmentLabel = (value: string) => TAX_TREATMENTS.find((t) => t.value === value)?.label ?? value;
const options = (items: readonly { value: string; label: string }[]) => items.map((i) => ({ label: i.label, value: i.value }));

/** Tax codes with the rate in force today (client-side table). */
export const TAX_CODE_COLUMNS: readonly DataColumn<TaxCode>[] = [
  { key: 'code', title: 'Code', value: (c) => c.code, sortable: true, searchable: true, width: 130, render: (c) => <b>{c.code}</b> },
  { key: 'name', title: 'Name', value: (c) => c.name, sortable: true, searchable: true },
  { key: 'kind', title: 'Kind', value: (c) => c.kind, width: 110, filterOptions: options(TAX_CODE_KINDS), responsive: ['md'] },
  { key: 'treatment', title: 'Treatment', value: (c) => c.treatment, width: 130, filterOptions: options(TAX_TREATMENTS), render: (c) => <Tag>{treatmentLabel(c.treatment)}</Tag>, exportValue: (c) => treatmentLabel(c.treatment) },
  {
    key: 'rate', title: 'Rate today', value: (c) => c.currentRate?.ratePercent ?? null, sortable: true, width: 120,
    render: (c) => (c.currentRate ? <span className="tabular-nums">{formatRate(c.currentRate.ratePercent)}</span> : <span className="text-ink-muted">Not yet in force</span>),
    exportValue: (c) => formatRate(c.currentRate?.ratePercent),
  },
  { key: 'versions', title: 'Rate versions', value: (c) => c.rates.length, width: 120, responsive: ['lg'] },
  activeColumn<TaxCode>(),
];

export const HSN_COLUMNS: readonly DataColumn<HsnCode>[] = [
  { key: 'code', title: 'Code', value: (h) => h.code, sortable: true, searchable: true, width: 120, render: (h) => <b>{h.code}</b> },
  { key: 'kind', title: 'Kind', value: (h) => h.kind, width: 100, filterOptions: options(HSN_KINDS).map((o) => ({ ...o, label: o.value })) },
  { key: 'description', title: 'Description', value: (h) => h.description, searchable: true },
  { key: 'defaultTaxCode', title: 'Default tax code', value: (h) => h.defaultTaxCode, sortable: true, searchable: true, width: 160 },
  activeColumn<HsnCode>(),
];

export const REGION_COLUMNS: readonly DataColumn<TaxRegion>[] = [
  { key: 'code', title: 'State code', value: (r) => r.code, sortable: true, searchable: true, width: 120 },
  { key: 'name', title: 'State', value: (r) => r.name, sortable: true, searchable: true },
  { key: 'intraStateComponent', title: 'Intra-state tax', value: (r) => r.intraStateComponent, width: 160, render: (r) => `CGST + ${r.intraStateComponent}` },
  activeColumn<TaxRegion>(),
];

const validity = (r: TaxRegistration) => `${formatAccountingDate(r.effectiveFrom)} – ${r.effectiveTo ? formatAccountingDate(r.effectiveTo) : 'open'}`;

/** Registrations with the GSTIN always masked. */
export const REGISTRATION_COLUMNS: readonly DataColumn<TaxRegistration>[] = [
  { key: 'unit', title: 'Company / branch', value: (r) => `${r.unitCode} ${r.unitName}`, sortable: true, searchable: true, render: (r) => <b>{r.unitCode} {r.unitName}</b> },
  { key: 'gstin', title: 'GSTIN', value: (r) => r.gstinMasked, width: 130 },
  { key: 'state', title: 'State', value: (r) => `${r.stateCode} ${r.stateName}`, sortable: true, width: 180, responsive: ['md'] },
  { key: 'registrationType', title: 'Type', value: (r) => r.registrationType, width: 120, filterOptions: [{ label: 'Regular', value: 'Regular' }, { label: 'Composition', value: 'Composition' }] },
  { key: 'legalName', title: 'Legal name', value: (r) => r.legalName, searchable: true, responsive: ['lg'] },
  { key: 'validity', title: 'In force', value: (r) => r.effectiveFrom, sortable: true, width: 220, render: validity, exportValue: validity },
  activeColumn<TaxRegistration>(),
];
