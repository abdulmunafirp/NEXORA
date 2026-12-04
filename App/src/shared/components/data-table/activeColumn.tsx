import { ActiveTag } from '@/shared/components/ActiveTag';
import { activeLabel } from '@/shared/formatting/activeLabel';
import type { DataColumn, FilterOption } from './tableModels';

/** Filter choices of an `active` column; the values are the API's boolean query values. */
export const ACTIVE_FILTER_OPTIONS: readonly FilterOption[] = [
  { label: 'Active', value: 'true' },
  { label: 'Inactive', value: 'false' },
];

/**
 * The standard "Status" column for a record's boolean `active` flag: key `active` (the API's sort and filter name),
 * sortable, filterable, a tag on screen and Active / Inactive in exports.
 */
export function activeColumn<T extends { readonly active: boolean }>(width = 120): DataColumn<T> {
  return {
    key: 'active',
    title: 'Status',
    value: (row) => row.active,
    exportValue: (row) => activeLabel(row.active),
    render: (row) => <ActiveTag active={row.active} />,
    sortable: true,
    width,
    filterOptions: ACTIVE_FILTER_OPTIONS,
  };
}
