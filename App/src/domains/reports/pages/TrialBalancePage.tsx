import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CheckBanner } from '../components/viewer/CheckBanner';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { AsOfField, BranchField, ChoiceField, IncludeZeroField, ModeField, PeriodRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { COLUMN_OPTIONS, describeParams, trialBalanceLevelText } from '../models/reportOptions';
import { trialBalanceExport } from '../components/viewer/trialBalanceRows';
import { TrialBalanceTable } from '../components/viewer/trialBalanceTable';
import { useReportExport } from '../hooks/useReportExport';
import { useReportScreen } from '../hooks/useReportScreen';
import { accountLedgerUrl, defaultAsOf, defaultPeriods } from '../models/drillDown';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import type { ReportForm, ReportTrialBalance } from '../models/reportModels';
import { single, withParam, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'trial-balance' as const,
  keys: ['asOf', 'periodFrom', 'periodTo', 'unitIds', 'level', 'columns', 'includeZero'],
  complete: (p: ReportParams) => single(p, 'asOf') !== undefined || (single(p, 'periodFrom') !== undefined && single(p, 'periodTo') !== undefined),
  defaults: defaultAsOf,
};
const MODES = [{ value: 'asOf', label: 'As of date' }, { value: 'periods', label: 'Periods' }];

function levelOptions(form: ReportForm) {
  const groups = Array.from({ length: form.maxGroupDepth }, (_, i) => ({ value: `group:${i + 1}`, label: `Groups, level ${i + 1}` }));
  return [{ value: 'account', label: 'Accounts' }, ...groups];
}

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  const mode = single(params, 'asOf') !== undefined || single(params, 'periodFrom') === undefined ? 'asOf' : 'periods';
  const switchMode = (next: string) => {
    const cleared = withParam(withParam(withParam(params, 'asOf', undefined), 'periodFrom', undefined), 'periodTo', undefined);
    onChange({ ...cleared, ...(next === 'asOf' ? defaultAsOf(form) : defaultPeriods(form)) });
  };
  return (
    <>
      <ModeField modes={MODES} mode={mode} onMode={switchMode} params={params} onChange={onChange} />
      {mode === 'asOf' ? <AsOfField params={params} onChange={onChange} /> : <PeriodRangeFields form={form} params={params} onChange={onChange} />}
      <BranchField form={form} params={params} onChange={onChange} />
      <ChoiceField name="level" label="Level" options={levelOptions(form)} fallback="account" params={params} onChange={onChange} />
      <ChoiceField name="columns" label="Columns" options={COLUMN_OPTIONS} fallback="total" params={params} onChange={onChange} />
      <IncludeZeroField params={params} onChange={onChange} />
    </>
  );
}

const balancedNote = (tb: ReportTrialBalance) => (tb.balanced ? 'Balanced: total debits equal total credits.' : 'Not balanced: total debits differ from total credits.');

function Screen({ form }: { readonly form: ReportForm }) {
  const screen = useReportScreen<ReportTrialBalance>(SPEC, form);
  const data = screen.data.state.phase === 'loaded' ? screen.data.state.data : null;
  const control = useReportExport({
    report: SPEC.report, params: screen.applied, unitIds: screen.unitIds, companyName: form.company.name, orientation: 'landscape', ready: data !== null,
    criteria: [...describeParams(form, screen.applied, trialBalanceLevelText), data ? `Data as of ${formatDateTime(data.meta.dataAsOf)}` : ''].filter((c) => c !== ''),
    build: () => (data ? Promise.resolve(trialBalanceExport(data, [balancedNote(data)])) : Promise.reject(new Error('Run the report first.'))),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(tb) => (
        <>
          <CheckBanner passed={tb.balanced} difference={tb.totals.closingDebit - tb.totals.closingCredit} />
          <TrialBalanceTable tb={tb} drill={(accountId) => accountLedgerUrl(form, screen.applied, accountId)} />
        </>
      )}
    </ReportViewer>
  );
}

/** Reports → Trial balance (FinancialReports.md §1.3; C6 plan §2.2). Replaces the Accounting Engine trial balance (P3-Q4). */
export default function TrialBalancePage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="trial-balance" title="Trial balance" subtitle="debit and credit balances of every account as of a date or for a range of periods.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
