import { Input, Select, Switch } from 'antd';
import type { Option } from '../../models/registerOptions';
import { many, single, withParam, type ReportParams } from '../../models/reportParams';
import { Field } from '../viewer/ParamFields';

interface NamedProps {
  readonly name: string;
  readonly label: string;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
}

interface SelectFieldProps extends NamedProps {
  readonly options: readonly Option[];
  /** Shown when nothing is chosen; with it the field can be cleared (the API default applies). */
  readonly placeholder?: string;
}

/** A single choice that is always kept in the URL when set (required groupings, optional mode / basis). */
export function SelectField({ name, label, options, placeholder, params, onChange }: SelectFieldProps) {
  return (
    <Field label={label}>
      <Select className="min-w-40" options={[...options]} value={single(params, name) ?? null} allowClear={placeholder !== undefined} placeholder={placeholder} aria-label={label}
        onChange={(v: string | undefined) => onChange(withParam(params, name, v))} />
    </Field>
  );
}

interface MultiFieldProps extends SelectFieldProps {
  /** Free values may be typed (e.g. source modules). */
  readonly tags?: boolean;
}

/** Several values of a list filter (types, accounts, categories …); empty = no filter. */
export function MultiSelectField({ name, label, options, placeholder, params, onChange, tags = false }: MultiFieldProps) {
  return (
    <Field label={label}>
      <Select mode={tags ? 'tags' : 'multiple'} allowClear maxTagCount="responsive" optionFilterProp="label" className="w-56" options={[...options]}
        value={[...many(params, name)]} placeholder={placeholder ?? 'All'} aria-label={label} onChange={(v: string[]) => onChange(withParam(params, name, v))} />
    </Field>
  );
}

/** A free text parameter (number range). */
export function TextField({ name, label, params, onChange }: NamedProps) {
  return (
    <Field label={label}>
      <Input allowClear className="w-36" value={single(params, name) ?? ''} aria-label={label} onChange={(e) => onChange(withParam(params, name, e.target.value.trim()))} />
    </Field>
  );
}

/** An on / off parameter kept as `true` (absent = off). */
export function SwitchField({ name, label, on, off, params, onChange }: NamedProps & { readonly on: string; readonly off: string }) {
  return (
    <Field label={label}>
      <Switch checked={single(params, name) === 'true'} checkedChildren={on} unCheckedChildren={off} aria-label={label} onChange={(v) => onChange(withParam(params, name, v ? 'true' : undefined))} />
    </Field>
  );
}
