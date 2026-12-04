import type { DataColumn, FilterOption } from '@/shared/components/data-table';
import { RowActions } from '@/shared/components/IconAction';
import { displayValue, levelText, moduleTitle, SOURCE_LABELS, type EffectiveSetting, type SettingSource } from '../models/settingModels';
import { EffectiveCell, LevelActions, LevelCell, SettingName, SourceTag, type SettingAction } from './SettingCells';

const SOURCE_OPTIONS = (Object.keys(SOURCE_LABELS) as SettingSource[]).map((s) => ({ label: SOURCE_LABELS[s], value: s }));

const effectiveText = (s: EffectiveSetting) => (s.preview ? `${displayValue(s.effectiveValue)} (e.g. ${s.preview})` : displayValue(s.effectiveValue));

/**
 * Columns of the settings list (screen and export), loaded completely and sorted/filtered in the browser. The action
 * column (edit/reset per level, by permission) is left out of exports.
 */
export function settingColumns(onAction: (action: SettingAction) => void, modules: readonly FilterOption[]): readonly DataColumn<EffectiveSetting>[] {
  return [
    { key: 'module', title: 'Module', value: (s) => s.module, exportValue: (s) => moduleTitle(s.module), sortable: true, width: 130, filterOptions: modules },
    { key: 'key', title: 'Setting', value: (s) => s.key, exportValue: (s) => `${s.key} – ${s.description}`, sortable: true, searchable: true, render: (s) => <SettingName setting={s} /> },
    { key: 'effective', title: 'Effective value', value: effectiveText, width: 240, render: (s) => <EffectiveCell setting={s} /> },
    {
      key: 'source', title: 'Source', value: (s) => s.source, exportValue: (s) => SOURCE_LABELS[s.source], sortable: true, width: 140,
      filterOptions: SOURCE_OPTIONS, render: (s) => <SourceTag source={s.source} />,
    },
    { key: 'organization', title: 'Organisation', value: (s) => levelText(s.allowOrganization, s.organization), width: 160, responsive: ['md'], render: (s) => <LevelCell allowed={s.allowOrganization} level={s.organization} /> },
    { key: 'global', title: 'Global', value: (s) => levelText(s.allowGlobal, s.global), width: 160, responsive: ['md'], render: (s) => <LevelCell allowed={s.allowGlobal} level={s.global} /> },
    {
      key: 'actions', title: 'Actions', value: () => '', width: 150, exportable: false,
      render: (s) => <RowActions><LevelActions setting={s} scope="Organization" onAction={onAction} /><LevelActions setting={s} scope="Global" onAction={onAction} /></RowActions>,
    },
  ];
}
