import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { SUPPLIER_TYPE_LABEL, type PartyMasterListItem, type PartySide, type SupplierType } from '../models/partyMasterModels';

const supplierTypeText = (p: PartyMasterListItem) => (p.supplierType ? SUPPLIER_TYPE_LABEL[p.supplierType] : '');

/** Code with the walk-in tag and, for a party that is both, a "Both" tag. */
function codeCell(p: PartyMasterListItem) {
  return (
    <span className="inline-flex flex-wrap items-center gap-1">
      <b>{p.code}</b>
      {p.isWalkIn && <Tag color="blue">Walk-in</Tag>}
      {p.partyType === 'Both' && <Tag>Both</Tag>}
    </span>
  );
}

const CODE: DataColumn<PartyMasterListItem> = { key: 'code', title: 'Code', value: (p) => p.code, sortable: true, width: 170, render: codeCell };
const NAME: DataColumn<PartyMasterListItem> = { key: 'name', title: 'Name', value: (p) => p.name, sortable: true, ellipsis: true };
const CATEGORY: DataColumn<PartyMasterListItem> = { key: 'category', title: 'Category', value: (p) => p.category ?? '', sortable: true, searchable: true, width: 130, responsive: ['md'] };
const STATE: DataColumn<PartyMasterListItem> = { key: 'stateCode', title: 'State', value: (p) => p.stateCode ?? '', width: 80, responsive: ['md'] };
const GSTIN: DataColumn<PartyMasterListItem> = { key: 'gstinMasked', title: 'GSTIN', value: (p) => p.gstinMasked ?? '', width: 130, responsive: ['lg'] };
const MOBILE: DataColumn<PartyMasterListItem> = { key: 'mobile', title: 'Mobile', value: (p) => p.mobile ?? '', width: 140, responsive: ['lg'] };

const SUPPLIER_TYPE: DataColumn<PartyMasterListItem> = {
  key: 'supplierType', title: 'Supplier type', value: supplierTypeText, width: 170,
  filterOptions: (Object.keys(SUPPLIER_TYPE_LABEL) as SupplierType[]).map((t) => ({ label: SUPPLIER_TYPE_LABEL[t], value: t })),
};

/** Columns of the Customers list (screen and export); keys match the server's sort and filter names. */
const CUSTOMER_COLUMNS: readonly DataColumn<PartyMasterListItem>[] = [CODE, NAME, CATEGORY, STATE, GSTIN, MOBILE, activeColumn<PartyMasterListItem>()];

/** Columns of the Suppliers and karigars list: the supplier type filters the list (karigars = job workers). */
const SUPPLIER_COLUMNS: readonly DataColumn<PartyMasterListItem>[] = [CODE, { ...NAME, width: 220 }, SUPPLIER_TYPE, CATEGORY, STATE, GSTIN, MOBILE, activeColumn<PartyMasterListItem>()];

export function partyMasterColumns(side: PartySide): readonly DataColumn<PartyMasterListItem>[] {
  return side === 'Customer' ? CUSTOMER_COLUMNS : SUPPLIER_COLUMNS;
}
