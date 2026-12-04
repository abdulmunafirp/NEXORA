import { DatePicker, Radio, Select, Switch } from 'antd';
import dayjs from 'dayjs';
import type { ReactNode } from 'react';
import { datePattern } from '@/shared/formatting/dateFormat';
import type { ReportForm } from '../../models/reportModels';
import { periodOptions } from '../../models/reportOptions';
import { many, single, withParam, type ReportParams } from '../../models/reportParams';

/** A parameter field: the label above the control. */
export function Field({ label, children }: { readonly label: string; readonly children: ReactNode }) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      <span className="text-ink-muted">{label}</span>
      {children}
    </label>
  );
}

export interface ParamProps {
  readonly form: ReportForm;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
}

export function PeriodRangeFields({ form, params, onChange }: ParamProps) {
  const options = periodOptions(form);
  const from = single(params, 'periodFrom');
  const to = single(params, 'periodTo');
  return (
    <>
      <Field label="From period">
        <Select showSearch optionFilterProp="label" className="min-w-48" options={options} value={from ?? null} placeholder="Period" aria-label="From period"
          onChange={(v: string) => onChange(withParam(withParam(params, 'periodFrom', v), 'periodTo', to ?? v))} />
      </Field>
      <Field label="To period">
        <Select showSearch optionFilterProp="label" className="min-w-48" options={options} value={to ?? null} placeholder="Period" aria-label="To period"
          onChange={(v: string) => onChange(withParam(params, 'periodTo', v))} />
      </Field>
    </>
  );
}

export function AsOfField({ params, onChange }: Omit<ParamProps, 'form'>) {
  const asOf = single(params, 'asOf');
  return (
    <Field label="As of">
      <DatePicker allowClear={false} format={datePattern()} value={asOf ? dayjs(asOf) : null} aria-label="As of date"
        onChange={(v) => onChange(withParam(params, 'asOf', v ? v.format('YYYY-MM-DD') : undefined))} />
    </Field>
  );
}

export function DateRangeFields({ params, onChange }: Omit<ParamProps, 'form'>) {
  const from = single(params, 'from');
  const to = single(params, 'to');
  return (
    <Field label="Dates">
      <DatePicker.RangePicker allowClear={false} format={datePattern()} value={from && to ? [dayjs(from), dayjs(to)] : null} aria-label="Date range"
        onChange={(v) => onChange(withParam(withParam(params, 'from', v?.[0]?.format('YYYY-MM-DD')), 'to', v?.[1]?.format('YYYY-MM-DD')))} />
    </Field>
  );
}

export function BranchField({ form, params, onChange }: ParamProps) {
  const options = form.branches.map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }));
  return (
    <Field label="Branches">
      <Select mode="multiple" allowClear maxTagCount="responsive" optionFilterProp="label" className="min-w-56 max-w-96" options={options}
        value={[...many(params, 'unitIds')]} placeholder={form.companyWide ? 'All branches' : 'All my branches'} aria-label="Branches"
        onChange={(v: string[]) => onChange(withParam(params, 'unitIds', v))} />
    </Field>
  );
}

interface ChoiceProps extends Omit<ParamProps, 'form'> {
  readonly name: string;
  readonly label: string;
  readonly options: readonly { readonly value: string; readonly label: string }[];
  readonly fallback: string;
  readonly disabled?: boolean;
}

/** A single choice kept in the URL (level, columns, comparative …); the fallback is the API default and is not stored. */
export function ChoiceField({ name, label, options, fallback, params, onChange, disabled = false }: ChoiceProps) {
  return (
    <Field label={label}>
      <Select className="min-w-40" options={[...options]} value={single(params, name) ?? fallback} disabled={disabled} aria-label={label}
        onChange={(v: string) => onChange(withParam(params, name, v === fallback ? undefined : v))} />
    </Field>
  );
}

export function IncludeZeroField({ params, onChange }: Omit<ParamProps, 'form'>) {
  return (
    <Field label="Zero lines">
      <Switch checked={single(params, 'includeZero') === 'true'} checkedChildren="Shown" unCheckedChildren="Hidden" aria-label="Show zero lines"
        onChange={(v) => onChange(withParam(params, 'includeZero', v ? 'true' : undefined))} />
    </Field>
  );
}

interface ModeProps extends Omit<ParamProps, 'form'> {
  readonly modes: readonly { readonly value: string; readonly label: string }[];
  readonly mode: string;
  readonly onMode: (mode: string) => void;
}

/** As of / periods / dates switch; changing it clears the other mode's keys (the caller decides which). */
export function ModeField({ modes, mode, onMode }: ModeProps) {
  return (
    <Field label="Range">
      <Radio.Group optionType="button" size="middle" value={mode} options={modes.map((m) => ({ value: m.value, label: m.label }))} onChange={(e) => onMode(String(e.target.value))} />
    </Field>
  );
}

export function AccountField({ form, params, onChange, multiple }: ParamProps & { readonly multiple: boolean }) {
  const options = form.accounts.map((a) => ({ value: a.id, label: `${a.code} ${a.name}${a.active ? '' : ' (inactive)'}` }));
  if (multiple) {
    return (
      <Field label="Accounts">
        <Select mode="multiple" allowClear showSearch maxTagCount="responsive" optionFilterProp="label" className="min-w-72 max-w-120" options={options}
          value={[...many(params, 'accountIds')]} placeholder="Every account with postings" aria-label="Accounts" onChange={(v: string[]) => onChange(withParam(params, 'accountIds', v))} />
      </Field>
    );
  }
  return (
    <Field label="Account">
      <Select showSearch optionFilterProp="label" className="min-w-72" options={options} value={single(params, 'accountId') ?? null} placeholder="Choose an account" aria-label="Account"
        onChange={(v: string) => onChange(withParam(withParam(params, 'accountId', v), 'partyId', undefined))} />
    </Field>
  );
}
