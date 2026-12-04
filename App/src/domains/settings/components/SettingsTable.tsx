import { DataTable, type DataColumn, type TableExportControl, type TableQuery } from '@/shared/components/data-table';
import type { PagedResult } from '@/shared/api/apiTypes';
import type { EffectiveSetting } from '../models/settingModels';

interface SettingsTableProps {
  readonly columns: readonly DataColumn<EffectiveSetting>[];
  readonly page: PagedResult<EffectiveSetting>;
  readonly loading: boolean;
  readonly query: TableQuery;
  readonly onQueryChange: (query: TableQuery) => void;
  readonly onReset: () => void;
  readonly exporter: TableExportControl | undefined;
}

/**
 * All settings of the active organisation (ConfigurationSettings.md §1.3) in one table: module, effective value and
 * source, the value per level and edit/reset actions. Searched, filtered and sorted in the browser.
 */
export function SettingsTable(props: SettingsTableProps) {
  return <DataTable<EffectiveSetting> {...props} rowKey={(s) => s.key} searchPlaceholder="Search settings" scrollX={1100} emptyText="No settings match." />;
}
