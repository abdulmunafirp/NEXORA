import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { summaryExport } from '../components/registers/registerExport';
import { SelectField } from '../components/registers/registerFields';
import { SummaryTable } from '../components/registers/summaryTable';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { AccountField, BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { loadedData, useScreenExport } from '../hooks/usePagedReport';
import { useReportScreen } from '../hooks/useReportScreen';
import { accountLedgerUrl, defaultDates } from '../models/drillDown';
import { SUMMARY_DIMENSIONS, type TransactionSummary } from '../models/registerModels';
import { accountName, listText, summaryGroupingText } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'transaction-summary' as const,
  keys: ['from', 'to', 'groupBy', 'thenBy', 'accountIds', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined && single(p, 'groupBy') !== undefined,
  defaults: (form: ReportForm): ReportParams => ({ ...defaultDates(form), groupBy: 'account' }),
};

const dimensionLabel = (value: string | null | undefined) => SUMMARY_DIMENSIONS.find((d) => d.value === value)?.label ?? '';

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  const thenOptions = SUMMARY_DIMENSIONS.filter((d) => d.value !== single(params, 'groupBy'));
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <SelectField name="groupBy" label="Group by" options={SUMMARY_DIMENSIONS} params={params} onChange={(p) => onChange(single(p, 'thenBy') === single(p, 'groupBy') ? { ...p, thenBy: undefined } : p)} />
      <SelectField name="thenBy" label="Then by" options={thenOptions} placeholder="None" params={params} onChange={onChange} />
      <AccountField form={form} params={params} onChange={onChange} multiple />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

function Screen({ form }: { readonly form: ReportForm }) {
  const screen = useReportScreen<TransactionSummary>(SPEC, form);
  const data = loadedData(screen);
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, orientation: 'portrait', extras: [summaryGroupingText(screen.applied), listText(screen.applied, 'accountIds', 'Accounts', accountName(form))].filter((t) => t !== ''),
    build: (d) => summaryExport(d, dimensionLabel(d.groupBy), d.thenBy ? dimensionLabel(d.thenBy) : null),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(summary) => (
        <SummaryTable summary={summary} groupLabel={dimensionLabel(summary.groupBy)} thenLabel={summary.thenBy ? dimensionLabel(summary.thenBy) : null}
          drill={summary.groupBy === 'account' ? (accountId) => accountLedgerUrl(form, screen.applied, accountId) : null} />
      )}
    </ReportViewer>
  );
}

/** Reports → Transaction summary (RegistersAndSubledgerReports.md §1.5; C6 plan §2.5). */
export default function TransactionSummaryPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="transaction-summary" title="Transaction summary" subtitle="debits, credits and line counts of the posted lines, grouped by account, journal type, source module or period.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
