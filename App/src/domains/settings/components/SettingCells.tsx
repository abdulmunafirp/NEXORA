import { EditOutlined, GlobalOutlined, UndoOutlined } from '@ant-design/icons';
import { Popconfirm, Space, Tag, Typography } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { IconAction } from '@/shared/components/IconAction';
import { displayValue, SettingPermissions, SOURCE_LABELS, type EffectiveSetting, type SettingLevel, type SettingScope, type SettingSource } from '../models/settingModels';

/** What the user asked to do with a setting. */
export type SettingAction = { readonly kind: 'edit' | 'reset'; readonly setting: EffectiveSetting; readonly scope: SettingScope };

const SOURCE_COLORS: Readonly<Record<SettingSource, string>> = { Organization: 'blue', Global: 'purple', Default: 'default' };

export function SettingName({ setting }: { readonly setting: EffectiveSetting }) {
  return <div className="flex flex-col"><strong>{setting.key}</strong><Typography.Text type="secondary">{setting.description}</Typography.Text></div>;
}

export function SourceTag({ source }: { readonly source: SettingSource }) {
  return <Tag color={SOURCE_COLORS[source]}>{SOURCE_LABELS[source]}</Tag>;
}

export function EffectiveCell({ setting }: { readonly setting: EffectiveSetting }) {
  return (
    <div className="flex flex-col gap-1">
      <Typography.Text code>{displayValue(setting.effectiveValue)}</Typography.Text>
      {setting.preview && <Typography.Text type="secondary">Example: {setting.preview}</Typography.Text>}
    </div>
  );
}

export function LevelCell({ allowed, level }: { readonly allowed: boolean; readonly level: SettingLevel | null }) {
  if (!allowed) return <Typography.Text type="secondary">Not allowed</Typography.Text>;
  return level ? <Typography.Text code>{displayValue(level.value)}</Typography.Text> : <Typography.Text type="secondary">Inherited</Typography.Text>;
}

/**
 * Edit / reset per level as icon-only buttons with the action name as tooltip and accessible label (next_step.md R4),
 * each shown only with its permission (the server enforces them).
 */
export function LevelActions({ setting, scope, onAction }: { readonly setting: EffectiveSetting; readonly scope: SettingScope; readonly onAction: (action: SettingAction) => void }) {
  const { has } = usePermissions();
  const organization = scope === 'Organization';
  const allowed = organization ? setting.allowOrganization : setting.allowGlobal;
  if (!allowed || !has(organization ? SettingPermissions.configure : SettingPermissions.configureGlobal)) return null;
  const stored = organization ? setting.organization : setting.global;
  const name = organization ? 'organisation' : 'global';
  return (
    <Space size={4}>
      <IconAction title={`Edit ${name}`} tone="edit" icon={organization ? <EditOutlined /> : <GlobalOutlined />} onClick={() => onAction({ kind: 'edit', setting, scope })} />
      {stored && (
        <Popconfirm title={`Remove the ${name} value? The setting falls back to the next level.`} onConfirm={() => onAction({ kind: 'reset', setting, scope })}>
          <IconAction title={`Reset ${name}`} tone="warning" icon={<UndoOutlined />} />
        </Popconfirm>
      )}
    </Space>
  );
}
