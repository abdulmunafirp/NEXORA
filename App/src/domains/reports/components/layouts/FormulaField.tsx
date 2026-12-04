import { AutoComplete, Typography } from 'antd';
import { UNCLASSIFIED } from '../../models/layoutModels';
import { formulaProblem } from '../../models/layoutTree';
import { Field } from '../viewer/ParamFields';

interface FormulaFieldProps {
  readonly value: string | null;
  readonly codes: readonly string[];
  readonly onChange: (formula: string) => void;
}

/** The text before the last term being typed, and that term ('+CU' → ['+', 'CU']). */
function splitLast(value: string): { readonly head: string; readonly term: string } {
  const match = /^(.*[+-]\s*)([A-Z0-9_]*)$/.exec(value);
  return match ? { head: match[1] ?? '', term: match[2] ?? '' } : { head: value, term: '' };
}

/** Formula of a Total / Check line with line-code autocomplete and a live syntax check ('+CODE -CODE'). */
export function FormulaField({ value, codes, onChange }: FormulaFieldProps) {
  const text = value ?? '';
  const { head, term } = splitLast(text);
  const options = [...codes, UNCLASSIFIED].filter((c) => term !== '' && c.startsWith(term) && c !== term).slice(0, 20).map((c) => ({ value: `${head}${c}`, label: c }));
  const problem = formulaProblem(text, codes);
  return (
    <Field label="Formula">
      <AutoComplete value={text} options={options} placeholder="+LINE_A -LINE_B" aria-label="Formula" onChange={(v: string) => onChange(v.toUpperCase())} />
      {problem ? <Typography.Text type="danger">{problem}</Typography.Text> : <Typography.Text type="success">Formula is valid.</Typography.Text>}
    </Field>
  );
}
