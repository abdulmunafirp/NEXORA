import type { ReportForm } from '../../models/reportModels';
import { COLUMN_OPTIONS, COMPARATIVE_OPTIONS, LEVEL_OPTIONS } from '../../models/reportOptions';
import { single, withParam, type ReportParams } from '../../models/reportParams';
import { AsOfField, BranchField, ChoiceField, IncludeZeroField, PeriodRangeFields } from './ParamFields';


interface FieldsProps {
  readonly form: ReportForm;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
}

/** Branch columns and comparatives exclude each other (the API refuses the combination). */
function ColumnsAndComparative({ params, onChange, columns }: Omit<FieldsProps, 'form'> & { readonly columns: boolean }) {
  const branchColumns = single(params, 'columns') === 'branch';
  return (
    <>
      {columns && <ChoiceField name="columns" label="Columns" options={COLUMN_OPTIONS} fallback="total" params={params}
        onChange={(p) => onChange(single(p, 'columns') === 'branch' ? withParam(p, 'comparative', undefined) : p)} />}
      <ChoiceField name="comparative" label="Comparative" options={COMPARATIVE_OPTIONS} fallback="none" params={params} onChange={onChange} disabled={branchColumns} />
    </>
  );
}

/** Profit and Loss / Cash Flow: periods, branches, level, columns, comparative, zero lines. */
export function PeriodStatementFields({ form, params, onChange }: FieldsProps) {
  return (
    <>
      <PeriodRangeFields form={form} params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
      <ChoiceField name="level" label="Detail" options={LEVEL_OPTIONS} fallback="line" params={params} onChange={onChange} />
      <ColumnsAndComparative params={params} onChange={onChange} columns />
      <IncludeZeroField params={params} onChange={onChange} />
    </>
  );
}

/** Balance Sheet: as of, branches, level, comparative, zero lines (no branch columns). */
export function BalanceSheetFields({ form, params, onChange }: FieldsProps) {
  return (
    <>
      <AsOfField params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
      <ChoiceField name="level" label="Detail" options={LEVEL_OPTIONS} fallback="line" params={params} onChange={onChange} />
      <ColumnsAndComparative params={params} onChange={onChange} columns={false} />
      <IncludeZeroField params={params} onChange={onChange} />
    </>
  );
}
