import dayjs from 'dayjs';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CategoryFields } from '../components/opreports/categoryFields';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { stockSummaryExport } from '../components/opreports/stockExport';
import { chosenText, locationOptions, purityOptions } from '../components/opreports/stockOptions';
import { StockSummaryTable } from '../components/opreports/stockSummaryTable';
import { MultiSelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { AsOfField, BranchField, IncludeZeroField } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { loadedData, useScreenExport } from '../hooks/usePagedReport';
import { useReportScreen } from '../hooks/useReportScreen';
import { categoryTexts } from '../models/categoryOptions';
import type { ReportForm } from '../models/reportModels';
import { many, single, type ReportParams } from '../models/reportParams';
import { STOCK_GROUPS, type StockSummary } from '../models/stockReportModels';

const SPEC = {
  report: 'stock-summary' as const,
  keys: ['asOf', 'groupBy', 'locationIds', 'mainCategoryIds', 'categoryIds', 'purityIds', 'includeZero', 'unitIds'],
  multi: ['groupBy'],
  complete: (p: ReportParams) => single(p, 'asOf') !== undefined,
  defaults: (): ReportParams => ({ asOf: dayjs().format('YYYY-MM-DD') }),
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <AsOfField params={params} onChange={onChange} />
      <MultiSelectField name="groupBy" label="Group by" options={STOCK_GROUPS} placeholder="Branch, location, subcategory, purity" params={params} onChange={onChange} />
      <MultiSelectField name="locationIds" label="Locations" options={locationOptions(form)} params={params} onChange={onChange} />
      <CategoryFields form={form} params={params} onChange={onChange} />
      <MultiSelectField name="purityIds" label="Purities" options={purityOptions(form)} params={params} onChange={onChange} />
      <IncludeZeroField params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

function extrasOf(form: ReportForm, p: ReportParams): string[] {
  const groups = many(p, 'groupBy');
  return [groups.length ? `Grouped by ${groups.map((g) => STOCK_GROUPS.find((o) => o.value === g)?.label.toLowerCase() ?? g).join(', ')}` : 'Grouped by branch, location, subcategory, purity', chosenText(locationOptions(form), many(p, 'locationIds'), 'Locations'),
    ...categoryTexts(form, p), chosenText(purityOptions(form), many(p, 'purityIds'), 'Purities')].filter((t) => t !== '');
}

function Screen({ form }: { readonly form: ReportForm }) {
  const screen = useReportScreen<StockSummary>(SPEC, form);
  const data = loadedData(screen);
  const control = useScreenExport({ form, report: SPEC.report, screen, data, extras: [...extrasOf(form, screen.applied), ...operationalExtras(data?.meta)], build: stockSummaryExport });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(summary) => <StockSummaryTable summary={summary} />}
    </ReportViewer>
  );
}

/** Reports → Stock summary (OperationalReports.md §2.5; C12 plan E-C12-7). */
export default function StockSummaryPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="stock-summary" title="Stock summary" subtitle="on-hand pieces, weights and value as of a date, by branch, location, main category, subcategory and purity.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
