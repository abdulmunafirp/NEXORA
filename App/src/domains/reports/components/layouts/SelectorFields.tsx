import { Select, Switch } from 'antd';
import { ACCOUNT_TYPES_OF_STATEMENT, CASH_FLOW_SECTIONS, type LayoutKind, type LayoutLine } from '../../models/layoutModels';
import type { ReportForm } from '../../models/reportModels';
import { Field } from '../viewer/ParamFields';

interface SelectorFieldsProps {
  readonly kind: LayoutKind;
  readonly line: LayoutLine;
  readonly form: ReportForm;
  readonly onChange: (change: Partial<LayoutLine>) => void;
}

const PROFIT_TYPES = ['INCOME', 'EXPENSE'];
const CONTRA_OPTIONS = [{ value: 'any', label: 'Any account' }, { value: 'contra', label: 'Contra accounts only' }, { value: 'normal', label: 'Non-contra accounts only' }];
const contraValue = (contra: boolean | null) => {
  if (contra === null) return 'any';
  return contra ? 'contra' : 'normal';
};
const contraOf = (value: string) => (value === 'any' ? null : value === 'contra');
const list = (values: string[]) => (values.length > 0 ? values : null);

/** Account types the line may select: the statement's, plus income / expense for a non-cash cash flow line. */
function typesOf(kind: LayoutKind, line: LayoutLine): readonly string[] {
  return kind === 'CF' && line.nonCash ? [...ACCOUNT_TYPES_OF_STATEMENT.CF, ...PROFIT_TYPES] : ACCOUNT_TYPES_OF_STATEMENT[kind];
}

function categoryOptions(kind: LayoutKind) {
  const values = kind === 'CF' ? ['Operating', 'Investing', 'Financing'] : ['Cash', 'Operating', 'Investing', 'Financing', 'None'];
  return values.map((v) => ({ value: v, label: v }));
}

function MultiField({ label, value, options, onChange, placeholder }: { readonly label: string; readonly value: readonly string[] | null; readonly options: { value: string; label: string }[]; readonly onChange: (v: string[]) => void; readonly placeholder: string }) {
  return (
    <Field label={label}>
      <Select mode="multiple" allowClear showSearch optionFilterProp="label" maxTagCount="responsive" options={options} value={[...(value ?? [])]} placeholder={placeholder} aria-label={label} onChange={onChange} />
    </Field>
  );
}

/** Cash flow section and the non-cash flag of an Accounts line. */
function CashFlowFields({ line, onChange }: Pick<SelectorFieldsProps, 'line' | 'onChange'>) {
  return (
    <div className="flex flex-wrap gap-3">
      <Field label="Section">
        <Select className="min-w-40" value={line.cashFlowSection ?? null} options={CASH_FLOW_SECTIONS.map((s) => ({ value: s, label: s }))} placeholder="Section" aria-label="Section"
          onChange={(v: string) => onChange({ cashFlowSection: v })} />
      </Field>
      <Field label="Non-cash adjustment">
        <Switch checked={line.nonCash} aria-label="Non-cash adjustment" onChange={(v) => onChange({ nonCash: v, ...(v ? { cashFlowSection: 'Operating' } : {}) })} />
      </Field>
    </div>
  );
}

/** Selector of an Accounts line (§1.1.1): classifications, cash-flow categories, contra filter, groups, accounts and exclusions. */
export function SelectorFields({ kind, line, form, onChange }: SelectorFieldsProps) {
  const types = typesOf(kind, line);
  const classes = form.classifications.filter((c) => types.includes(c.accountTypeCode)).map((c) => ({ value: c.code, label: `${c.code} – ${c.name}` }));
  const groups = form.groups.filter((g) => types.includes(g.accountTypeCode)).map((g) => ({ value: g.id, label: `${g.code} ${g.name}` }));
  const accounts = form.accounts.filter((a) => types.includes(a.accountTypeCode)).map((a) => ({ value: a.id, label: `${a.code} ${a.name}` }));
  return (
    <div className="flex flex-col gap-3">
      {kind === 'CF' && <CashFlowFields line={line} onChange={onChange} />}
      <MultiField label="Classifications" value={line.classificationCodes} options={classes} placeholder="Any classification" onChange={(v) => onChange({ classificationCodes: list(v) })} />
      <MultiField label="Cash-flow categories" value={line.cashFlowCategories} options={categoryOptions(kind)} placeholder="Any category" onChange={(v) => onChange({ cashFlowCategories: list(v) })} />
      <Field label="Contra accounts">
        <Select value={contraValue(line.contra)} options={CONTRA_OPTIONS} aria-label="Contra accounts" onChange={(v: string) => onChange({ contra: contraOf(v) })} />
      </Field>
      <MultiField label="Account groups (and below)" value={line.accountGroupIds} options={groups} placeholder="No group filter" onChange={(v) => onChange({ accountGroupIds: list(v) })} />
      <MultiField label="Accounts" value={line.accountIds} options={accounts} placeholder="No account filter" onChange={(v) => onChange({ accountIds: list(v) })} />
      <MultiField label="Excluded accounts" value={line.excludeAccountIds} options={accounts} placeholder="None excluded" onChange={(v) => onChange({ excludeAccountIds: list(v) })} />
    </div>
  );
}
