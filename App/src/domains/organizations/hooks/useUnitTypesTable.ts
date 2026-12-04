import { useMemo, type ReactNode } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { unitTypeColumns } from '../components/unitTypeColumns';
import type { OrganizationUnitType } from '../models/organizationModels';
import { OrganizationPermissions } from '../models/organizationPermissions';
import { organizationService } from '../services/organizationService';

/**
 * State of the unit-type list: hierarchy order (sort order) unless the user sorts, the table query applied in the
 * browser, and the export (shown with `admin.organization.export`).
 */
export function useUnitTypesTable(types: readonly OrganizationUnitType[], actions: (type: OrganizationUnitType) => ReactNode) {
  const columns = useMemo(() => unitTypeColumns(types, actions), [types, actions]);
  const ordered = useMemo(() => [...types].sort((a, b) => a.sortOrder - b.sortOrder), [types]);
  const { query, setQuery, reset } = useTableQuery();
  const { page } = useClientTable(ordered, columns, query);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const enabled = usePermissions().has(OrganizationPermissions.export);
  const exporter = useTableExport({
    title: 'Organisation unit types',
    fileName: 'unit-types',
    columns,
    fetchRows: async () => applyQueryToExport(await organizationService.exportTypes(), columns, query),
    criteria: describeCriteria(query, columns),
    generatedBy,
    enabled,
  });
  return { columns, page, query, setQuery, reset, exporter };
}
