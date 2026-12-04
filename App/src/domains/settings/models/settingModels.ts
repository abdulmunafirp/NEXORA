/** Levels a value can be stored at (ConfigurationSettings.md §1.2). */
export type SettingScope = 'Global' | 'Organization';

/** Where the effective value comes from. */
export type SettingSource = 'Organization' | 'Global' | 'Default';

export type SettingDataType = 'String' | 'Integer' | 'Decimal' | 'Boolean' | 'Enum' | 'NumberingFormat' | 'Json';

/** Validation rules of a definition (min/max, regex, enum values, format or JSON schema). */
export interface SettingValidation {
  readonly min?: number;
  readonly max?: number;
  readonly regex?: string;
  readonly values?: readonly string[];
  readonly format?: string;
  readonly [rule: string]: unknown;
}

/** A stored value at one level; `rowVersion` must be sent back when it is changed. */
export interface SettingLevel {
  readonly value: unknown;
  readonly rowVersion: number;
  readonly modifiedAt: string | null;
  readonly modifiedBy: string | null;
}

/** One active setting with its levels and effective value (GET /api/v1/settings/effective). */
export interface EffectiveSetting {
  readonly key: string;
  readonly module: string;
  readonly dataType: SettingDataType;
  readonly description: string;
  readonly validation: SettingValidation | null;
  readonly allowGlobal: boolean;
  readonly allowOrganization: boolean;
  readonly defaultValue: unknown;
  readonly global: SettingLevel | null;
  readonly organization: SettingLevel | null;
  readonly effectiveValue: unknown;
  readonly source: SettingSource;
  /** Example number for numbering formats. */
  readonly preview: string | null;
}

export interface EffectiveSettings {
  readonly organizationId: string;
  readonly settings: readonly EffectiveSetting[];
}

/** Permission keys of the settings screen (Configuration catalogue). UI hints only; the API enforces them. */
export const SettingPermissions = {
  view: 'config.setting.view',
  configure: 'config.setting.configure',
  configureGlobal: 'config.setting.configure-global',
  export: 'config.setting.export',
} as const;

/** Display names of the setting modules (unknown modules are shown by their key). */
export const MODULE_TITLES: Readonly<Record<string, string>> = { general: 'General', security: 'Security', numbering: 'Numbering' };

export const moduleTitle = (module: string) => MODULE_TITLES[module] ?? module;

/** Display names of the value sources. */
export const SOURCE_LABELS: Readonly<Record<SettingSource, string>> = { Organization: 'Organisation', Global: 'Global', Default: 'Default' };

/** The value stored at one level as text: the value, "Inherited" when none, "Not allowed" when the level is not allowed. */
export function levelText(allowed: boolean, level: SettingLevel | null): string {
  if (!allowed) return 'Not allowed';
  return level ? displayValue(level.value) : 'Inherited';
}

/** Modules present in the list, in alphabetical order (options of the module filter). */
export function moduleOptions(settings: readonly EffectiveSetting[]) {
  return [...new Set(settings.map((s) => s.module))].sort().map((m) => ({ label: moduleTitle(m), value: m }));
}

/** A value for display: text as is, other JSON compact. */
export function displayValue(value: unknown): string {
  if (value === undefined || value === null) return '—';
  return typeof value === 'string' ? value : JSON.stringify(value);
}
