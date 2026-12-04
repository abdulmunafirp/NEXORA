import { requestData } from '@/shared/api/httpClient';
import type { ExportResult } from '@/shared/components/data-table';
import type { DisplayPreferences } from '@/shared/formatting/dateFormat';
import type { EffectiveSetting, EffectiveSettings, SettingScope } from '../models/settingModels';

const SETTINGS = '/api/v1/settings';
const settingUrl = (key: string, query?: URLSearchParams) => `${SETTINGS}/${encodeURIComponent(key)}${query ? `?${query.toString()}` : ''}`;

/**
 * Business settings API (Configuration service, ConfigurationSettings.md §1.2). Organisation values are for the active
 * organisation only; the server checks `config.setting.configure` / `configure-global` per level and audits each change.
 */
export const settingService = {
  effective: (organizationId: string, signal?: AbortSignal) =>
    requestData<EffectiveSettings>(`${SETTINGS}/effective?${new URLSearchParams({ organizationId }).toString()}`, signal ? { signal } : {}),
  /** Date format and time zone of the active organisation (any signed-in user). */
  display: (signal?: AbortSignal) => requestData<DisplayPreferences>(`${SETTINGS}/display`, signal ? { signal } : {}),
  /** All settings of the active organisation for an export (needs `config.setting.export`; audited by the server). */
  export: (organizationId: string) =>
    requestData<ExportResult<EffectiveSetting>>(`${SETTINGS}/export?${new URLSearchParams({ organizationId }).toString()}`),
  /** `rowVersion` of the stored value at that level (omit when the level has no value yet). */
  set: (key: string, scope: SettingScope, organizationId: string, value: unknown, rowVersion: number | undefined) =>
    requestData<EffectiveSetting>(settingUrl(key), {
      method: 'PUT',
      body: { scope, organizationId: scope === 'Organization' ? organizationId : null, value, rowVersion: rowVersion ?? null },
    }),
  /** Removes the value at a level; the setting falls back to the next level ("reset to inherited"). */
  reset: (key: string, scope: SettingScope, organizationId: string) =>
    requestData<EffectiveSetting>(settingUrl(key, new URLSearchParams(scope === 'Organization' ? { scope, organizationId } : { scope })), { method: 'DELETE' }),
};
