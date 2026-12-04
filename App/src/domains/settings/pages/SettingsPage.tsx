import { Card, Empty, Skeleton } from 'antd';
import { useCallback, useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useDisplayPreferences } from '@/shared/formatting/displayPreferencesContext';
import { useAction } from '@/shared/hooks/useAction';
import { SettingEditDialog } from '../components/SettingEditDialog';
import type { SettingAction } from '../components/SettingCells';
import { SettingsTable } from '../components/SettingsTable';
import { useEffectiveSettings } from '../hooks/useSettingData';
import { useSettingsTable } from '../hooks/useSettingsTable';
import { settingService } from '../services/settingService';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

/** Edit opens the dialog; reset removes the level's value right away (after the confirmation in the table). */
function useSettingActions(organizationId: string | null, reloadSettings: () => Promise<void>) {
  const [editing, setEditing] = useState<SettingAction | null>(null);
  const { run } = useAction();
  const reloadDisplay = useDisplayPreferences()?.reload;
  // A changed date format or time zone applies to every screen at once (next_step.md R5).
  const reload = useCallback(async () => {
    await Promise.all([reloadSettings(), reloadDisplay?.()]);
  }, [reloadSettings, reloadDisplay]);
  const act = useCallback((action: SettingAction) => {
    if (action.kind === 'edit') {
      setEditing(action);
      return;
    }
    if (!organizationId) return;
    void run(() => settingService.reset(action.setting.key, action.scope, organizationId), { success: 'The setting now uses the inherited value.' })
      .then(() => reload());
  }, [organizationId, reload, run]);
  const closeEditor = (changed: boolean) => {
    setEditing(null);
    if (changed) void reload();
  };
  return { editing, act, closeEditor };
}

/**
 * Administration → Settings (ConfigurationSettings.md §1.3): settings of the active organisation with module, effective
 * value and source, edit per level (by permission), reset to inherited, numbering format with live preview.
 */
export default function SettingsPage() {
  const { state, reload, organizationId } = useEffectiveSettings();
  const { editing, act, closeEditor } = useSettingActions(organizationId, reload);
  const table = useSettingsTable(state.data?.settings, organizationId, act);
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Settings" titleExtra={<ScreenHelpButton />} subtitle="Business settings of the active organisation: organisation value → global value → default." />
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      {!state.data && state.phase === 'loading' && <Skeleton active paragraph={{ rows: 8 }} />}
      {state.data && state.data.settings.length === 0 && <Empty description="No settings are registered yet." />}
      {state.data && state.data.settings.length > 0 && (
        <Card>
          <SettingsTable columns={table.columns} page={table.page} loading={state.phase === 'loading'} query={table.query}
            onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} />
        </Card>
      )}
      {editing && organizationId && <SettingEditDialog setting={editing.setting} scope={editing.scope} organizationId={organizationId} onClose={closeEditor} />}
    </div>
  );
}
