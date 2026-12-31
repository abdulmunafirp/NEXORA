import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { GstSummaryTables } from '../components/opreports/gstSummaryTable';
import { gstSummaryExport } from '../components/opreports/operationalExport';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { SelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { loadedData, useScreenExport } from '../hooks/usePagedReport';
import { useReportScreen } from '../hooks/useReportScreen';
import { defaultOperationalDates } from '../models/drillDown';
import { GST_GROUPS, type GstSummary } from '../models/operationalReportModels';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'gst-summary' as const,
  keys: ['from', 'to', 'groupBy', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultOperationalDates,
  autoRun: true,
};

const groupText = (p: ReportParams) => `Grouped by ${GST_GROUPS.find((g) => g.value === single(p, 'groupBy'))?.label ?? 'Rate'}`;

function Screen({ form }: { readonly form: ReportForm }) {
  const screen = useReportScreen<GstSummary>(SPEC, form);
  const data = loadedData(screen);
  const control = useScreenExport({ form, report: SPEC.report, screen, data, extras: [groupText(screen.applied), ...operationalExtras(data?.meta)], build: gstSummaryExport });
  const fields = (
    <>
      <DateRangeFields params={screen.draft} onChange={screen.setDraft} />
      <SelectField name="groupBy" label="Group by" options={GST_GROUPS} placeholder="Rate" params={screen.draft} onChange={screen.setDraft} />
      <BranchField form={form} params={screen.draft} onChange={screen.setDraft} />
    </>
  );
  return (
    <ReportViewer form={form} screen={screen} fields={fields} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(summary) => <GstSummaryTables summary={summary} />}
    </ReportViewer>
  );
}

/** Reports → GST summary (OperationalReports.md §2.3; C12 plan E-C12-7). */
export default function GstSummaryPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="gst-summary" title="GST summary" subtitle="output and input tax by rate, HSN or place of supply, with credit and debit notes.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
