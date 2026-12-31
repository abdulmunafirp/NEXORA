import { Form, Input, InputNumber, Select, Switch, Typography } from 'antd';
import type { RuleObject } from 'antd/es/form';
import { checkNumberingFormat, NUMBERING_FORMAT_MAX_LENGTH, previewNumberingFormat } from '../models/numberingFormat';
import type { EffectiveSetting } from '../models/settingModels';

/** IANA time zones the browser knows (the server validates the name itself). */
const TIME_ZONES: readonly string[] = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : [];

const numberingRule = {
  validator: (_: RuleObject, value: string | undefined) => {
    const broken = checkNumberingFormat(value ?? '');
    return broken ? Promise.reject(new Error(`Invalid format: ${broken}.`)) : Promise.resolve();
  },
};

const jsonRule = {
  validator: (_: RuleObject, value: string | undefined) => {
    try {
      JSON.parse(value ?? '');
      return Promise.resolve();
    } catch {
      return Promise.reject(new Error('Enter valid JSON.'));
    }
  },
};

/** Live example number below the numbering format input. */
function NumberingPreview() {
  const format = Form.useWatch<string | undefined>('value');
  const valid = format !== undefined && checkNumberingFormat(format) === null;
  return <Typography.Text type="secondary">Example: <strong>{valid ? previewNumberingFormat(format) : '—'}</strong></Typography.Text>;
}

function NumberingFormatField() {
  return (
    <>
      <Form.Item name="value" label="Format" rules={[{ required: true, message: 'Enter a format.' }, numberingRule]} className="mb-1"
        extra="Tokens: {TYPE} {FY} {FY:yy-yy} {YYYY} {MM} {BRANCH} and exactly one {SEQ:n} (n = 3–10). Other characters: letters, digits, - / _">
        <Input maxLength={NUMBERING_FORMAT_MAX_LENGTH} />
      </Form.Item>
      <div className="mb-4"><NumberingPreview /></div>
    </>
  );
}

function StringField({ setting }: { readonly setting: EffectiveSetting }) {
  const zones = setting.validation?.format === 'iana-time-zone' && TIME_ZONES.length > 0;
  const pattern = setting.validation?.regex ? [{ pattern: new RegExp(setting.validation.regex), message: 'The value does not have the required format.' }] : [];
  return (
    <Form.Item name="value" label="Value" rules={[{ required: true, message: 'Enter a value.' }, ...pattern]}>
      {zones ? <Select showSearch options={TIME_ZONES.map((zone) => ({ value: zone, label: zone }))} /> : <Input maxLength={1000} />}
    </Form.Item>
  );
}

/** The value editor matching the definition's data type (ConfigurationSettings.md §1.1). */
export function SettingValueInput({ setting }: { readonly setting: EffectiveSetting }) {
  const { validation } = setting;
  const range = { ...(validation?.min !== undefined ? { min: validation.min } : {}), ...(validation?.max !== undefined ? { max: validation.max } : {}) };
  switch (setting.dataType) {
    case 'NumberingFormat': return <NumberingFormatField />;
    case 'Boolean': return <Form.Item name="value" label="Value" valuePropName="checked"><Switch /></Form.Item>;
    case 'Enum': return <Form.Item name="value" label="Value" rules={[{ required: true }]}><Select options={(validation?.values ?? []).map((v) => ({ value: v, label: v }))} /></Form.Item>;
    case 'Integer':
    case 'Decimal':
      return <Form.Item name="value" label="Value" rules={[{ required: true, message: 'Enter a number.' }]}><InputNumber className="w-full" {...(setting.dataType === 'Integer' ? { precision: 0 } : {})} {...range} /></Form.Item>;
    case 'Json': return <Form.Item name="value" label="Value (JSON)" rules={[{ required: true }, jsonRule]}><Input.TextArea rows={6} /></Form.Item>;
    default: return <StringField setting={setting} />;
  }
}
