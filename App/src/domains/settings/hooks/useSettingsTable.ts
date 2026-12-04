import { useMemo } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import type { SettingAction } from '../components/SettingCells';
import { settingColumns } from '../components/settingColumns';
import { moduleOptions, SettingPermissions, type EffectiveSetting } from '../models/settingModels';
import { settingService } from '../services/settingService';

const BY_MODULE = { sort: { field: 'module', direction: 'asc' as const } };

/**
 * State of the settings list: one table for all modules (module column + filter), the table query applied in the
 * browser, and the export of the active organisation's settings (shown with `config.setting.export`).
 */
export function useSettingsTable(settings: readonly EffectiveSetting[] | undefined, organizationId: string | null, onAction: (action: SettingAction) => void) {
  const modules = useMemo(() => moduleOptions(settings ?? []), [settings]);
  const columns = useMemo(() => settingColumns(onAction, modules), [onAction, modules]);
  const { query, setQuery, reset } = useTableQuery(BY_MODULE);
  const { page } = useClientTable(settings, columns, query);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const enabled = usePermissions().has(SettingPermissions.export) && organizationId !== null;
  const exporter = useTableExport({
    title: 'Settings',
    fileName: 'settings',
    columns,
    fetchRows: async () => applyQueryToExport(await settingService.export(organizationId ?? ''), columns, query),
    criteria: describeCriteria(query, columns),
    generatedBy,
    enabled,
  });
  return { columns, page, query, setQuery, reset, exporter };
}
