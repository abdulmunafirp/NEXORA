import { Alert, Form, Modal, Typography } from 'antd';
import { applyFieldErrors, isConcurrencyConflict } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import type { EffectiveSetting, SettingScope } from '../models/settingModels';
import { settingService } from '../services/settingService';
import { SettingValueInput } from './SettingValueInput';

interface SettingEditDialogProps {
  readonly setting: EffectiveSetting;
  readonly scope: SettingScope;
  readonly organizationId: string;
  /** Called after a save (also after a concurrency conflict, so the latest version is loaded). */
  readonly onClose: (changed: boolean) => void;
}

/** JSON settings are edited as text; every other type as its own value. */
function toFormValue(setting: EffectiveSetting, value: unknown): unknown {
  return setting.dataType === 'Json' ? JSON.stringify(value, null, 2) : value;
}

function fromFormValue(setting: EffectiveSetting, value: unknown): unknown {
  return setting.dataType === 'Json' ? JSON.parse(String(value)) as unknown : value;
}

/** Sets the value at one level (ConfigurationSettings.md §1.2 step 3); starts from the level's value or the effective one. */
export function SettingEditDialog({ setting, scope, organizationId, onClose }: SettingEditDialogProps) {
  const [form] = Form.useForm<{ value: unknown }>();
  const { run, busy } = useAction();
  const level = scope === 'Organization' ? setting.organization : setting.global;
  // A concurrency conflict closes the dialog and reloads (the message asks to repeat the change on the latest value).
  const onError = (error: unknown) => {
    if (!isConcurrencyConflict(error)) return applyFieldErrors(form, error);
    onClose(true);
    return false;
  };
  const save = ({ value }: { value: unknown }) => void run(
    () => settingService.set(setting.key, scope, organizationId, fromFormValue(setting, value), level?.rowVersion),
    { success: 'Setting saved.', onError },
  ).then((saved) => saved && onClose(true));

  return (
    <Modal open title={`${scope === 'Organization' ? 'Organisation' : 'Global'} value`} okText="Save" confirmLoading={busy}
      onOk={() => form.submit()} onCancel={() => onClose(false)} destroyOnHidden>
      <Typography.Paragraph><strong>{setting.key}</strong> – {setting.description}</Typography.Paragraph>
      {scope === 'Global' && <Alert className="mb-4" type="warning" showIcon message="A global value applies to every organisation without its own value." />}
      <Form form={form} layout="vertical" initialValues={{ value: toFormValue(setting, level?.value ?? setting.effectiveValue) }} onFinish={save} disabled={busy}>
        <SettingValueInput setting={setting} />
      </Form>
    </Modal>
  );
}
