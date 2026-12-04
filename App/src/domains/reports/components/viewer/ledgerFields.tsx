import { defaultDates, defaultPeriods } from '../../models/drillDown';
import type { ReportForm } from '../../models/reportModels';
import { single, withParam, type ReportParams } from '../../models/reportParams';
import { DateRangeFields, ModeField, PeriodRangeFields } from './ParamFields';

const MODES = [{ value: 'periods', label: 'Periods' }, { value: 'dates', label: 'Dates' }];

/** Period range or date range of a ledger (X2); switching clears the other pair. */
export function LedgerRangeFields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  const mode = single(params, 'from') !== undefined ? 'dates' : 'periods';
  const switchMode = (next: string) => {
    const cleared = ['periodFrom', 'periodTo', 'from', 'to'].reduce((p, key) => withParam(p, key, undefined), params);
    onChange({ ...cleared, ...(next === 'dates' ? defaultDates(form) : defaultPeriods(form)) });
  };
  return (
    <>
      <ModeField modes={MODES} mode={mode} onMode={switchMode} params={params} onChange={onChange} />
      {mode === 'dates' ? <DateRangeFields params={params} onChange={onChange} /> : <PeriodRangeFields form={form} params={params} onChange={onChange} />}
    </>
  );
}
