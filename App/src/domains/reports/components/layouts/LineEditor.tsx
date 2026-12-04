import { Input, Radio, Select, Switch, Typography } from 'antd';
import { useState } from 'react';
import { KINDS_OF_STATEMENT, LINE_KIND_LABELS, type LayoutKind, type LayoutLine } from '../../models/layoutModels';
import { codeProblem } from '../../models/layoutTree';
import type { ReportForm } from '../../models/reportModels';
import { Field } from '../viewer/ParamFields';
import { FormulaField } from './FormulaField';
import { SelectorFields } from './SelectorFields';

interface LineEditorProps {
  readonly kind: LayoutKind;
  readonly line: LayoutLine;
  readonly lines: readonly LayoutLine[];
  readonly form: ReportForm;
  readonly onChange: (change: Partial<LayoutLine>) => void;
}

const FORMULA_KINDS = new Set(['Total', 'Check']);
const CLEARED_SELECTOR = { classificationCodes: null, accountGroupIds: null, accountIds: null, excludeAccountIds: null, cashFlowCategories: null, contra: null, cashFlowSection: null, nonCash: false };

/** A kind change drops what the new kind cannot have (selector, formula). */
function kindChange(lineKind: string): Partial<LayoutLine> {
  return { lineKind, ...(lineKind === 'Accounts' ? {} : CLEARED_SELECTOR), ...(FORMULA_KINDS.has(lineKind) ? {} : { formula: null }) };
}

/** The code is applied when the field is left (Enter or blur) and only when it is valid, so two lines never share a code. */
function CodeField({ line, lines, onChange }: Pick<LineEditorProps, 'line' | 'lines' | 'onChange'>) {
  const [draft, setDraft] = useState(line.code);
  const problem = codeProblem(draft, lines.filter((l) => l !== line));
  const apply = () => { if (!problem && draft !== line.code) onChange({ code: draft }); };
  return (
    <Field label="Code">
      <Input value={draft} maxLength={50} aria-label="Code" status={problem ? 'error' : ''} onChange={(e) => setDraft(e.target.value.toUpperCase())} onBlur={apply} onPressEnter={apply} />
      {problem && <Typography.Text type="danger">{problem}</Typography.Text>}
    </Field>
  );
}

function BasicFields({ kind, line, lines, onChange }: Omit<LineEditorProps, 'form'>) {
  return (
    <>
      <CodeField key={line.code} line={line} lines={lines} onChange={onChange} />
      <Field label="Label"><Input value={line.label} maxLength={200} aria-label="Label" onChange={(e) => onChange({ label: e.target.value })} /></Field>
      <Field label="Kind">
        <Select value={line.lineKind} aria-label="Kind" options={KINDS_OF_STATEMENT[kind].map((k) => ({ value: k, label: LINE_KIND_LABELS[k] ?? k }))} onChange={(v: string) => onChange(kindChange(v))} />
      </Field>
      <div className="flex flex-wrap gap-6">
        <Field label="Sign">
          <Radio.Group optionType="button" value={line.sign ?? 'AsIs'} options={[{ value: 'AsIs', label: 'As is (Dr − Cr)' }, { value: 'Reverse', label: 'Reverse (Cr − Dr)' }]} onChange={(e) => onChange({ sign: String(e.target.value) })} />
        </Field>
        <Field label="Show when zero"><Switch checked={line.showWhenZero} aria-label="Show when zero" onChange={(v) => onChange({ showWhenZero: v })} /></Field>
      </div>
    </>
  );
}

/** Editing of one layout line: code, label, kind, sign; the selector of an Accounts line; the formula of a Total / Check line. */
export function LineEditor({ kind, line, lines, form, onChange }: LineEditorProps) {
  return (
    <div className="flex flex-col gap-3">
      <BasicFields kind={kind} line={line} lines={lines} onChange={onChange} />
      {line.lineKind === 'Accounts' && <SelectorFields kind={kind} line={line} form={form} onChange={onChange} />}
      {FORMULA_KINDS.has(line.lineKind) && <FormulaField value={line.formula} codes={lines.map((l) => l.code)} onChange={(formula) => onChange({ formula })} />}
    </div>
  );
}
