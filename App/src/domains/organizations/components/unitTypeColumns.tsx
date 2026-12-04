import { Tag } from 'antd';
import type { ReactNode } from 'react';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import type { OrganizationUnitType } from '../models/organizationModels';

/** Names of the allowed parent types ("Root" for the root type). */
function parentNames(type: OrganizationUnitType, types: readonly OrganizationUnitType[]): string {
  if (type.isRoot) return 'Root';
  return type.allowedParentTypeIds.map((id) => types.find((t) => t.id === id)?.name ?? '').filter(Boolean).join(', ');
}

/**
 * Columns of the unit-type list (screen and export). Parent names come from the loaded list; the action column is
 * left out of exports.
 */
export function unitTypeColumns(types: readonly OrganizationUnitType[], actions: (type: OrganizationUnitType) => ReactNode): readonly DataColumn<OrganizationUnitType>[] {
  return [
    { key: 'code', title: 'Code', value: (t) => t.code, sortable: true, searchable: true, width: 160 },
    { key: 'name', title: 'Name', value: (t) => t.name, sortable: true, searchable: true },
    { key: 'parents', title: 'Allowed parents', value: (t) => parentNames(t, types), render: (t) => (t.isRoot ? <Tag>Root</Tag> : parentNames(t, types)) },
    {
      key: 'isFinancialEntity', title: 'Financial entity', value: (t) => t.isFinancialEntity, sortable: true, width: 150,
      filterOptions: [{ label: 'Yes', value: 'true' }, { label: 'No', value: 'false' }],
    },
    activeColumn<OrganizationUnitType>(),
    { key: 'actions', title: 'Actions', value: () => '', render: actions, width: 100, exportable: false },
  ];
}
