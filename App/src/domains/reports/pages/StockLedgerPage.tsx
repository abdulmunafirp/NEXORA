import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CategoryFields } from '../components/opreports/categoryFields';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { stockLedgerExport } from '../components/opreports/stockExport';
import { StockLedgerTable } from '../components/opreports/stockLedgerTable';
import { chosenText, locationOptions, purityOptions } from '../components/opreports/stockOptions';
import { MultiSelectField, TextField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { categoryTexts } from '../models/categoryOptions';
import { defaultOperationalDates } from '../models/drillDown';
import type { ReportForm } from '../models/reportModels';
import { many, single, type ReportParams } from '../models/reportParams';
import type { StockLedger, StockLedgerRow } from '../models/stockReportModels';

const SPEC = {
  report: 'stock-ledger' as const,
  keys: ['from', 'to', 'locationIds', 'mainCategoryIds', 'categoryIds', 'purityIds', 'tag', 'lot', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultOperationalDates,
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <MultiSelectField name="locationIds" label="Locations" options={locationOptions(form)} params={params} onChange={onChange} />
      <CategoryFields form={form} params={params} onChange={onChange} />
      <MultiSelectField name="purityIds" label="Purities" options={purityOptions(form)} params={params} onChange={onChange} />
      <TextField name="tag" label="Tag" params={params} onChange={onChange} />
      <TextField name="lot" label="Lot" params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

function extrasOf(form: ReportForm, p: ReportParams): string[] {
  return [chosenText(locationOptions(form), many(p, 'locationIds'), 'Locations'), ...categoryTexts(form, p),
    chosenText(purityOptions(form), many(p, 'purityIds'), 'Purities'), single(p, 'tag') ? `Tag ${single(p, 'tag')}` : '', single(p, 'lot') ? `Lot ${single(p, 'lot')}` : '']
    .filter((t) => t !== '');
}

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<StockLedger>(SPEC, form);
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, extras: [...extrasOf(form, screen.applied), ...operationalExtras(data?.meta)],
    build: async (d) => stockLedgerExport(d, await allPages<StockLedger, StockLedgerRow>(SPEC.report, screen.applied, d.rows.totalCount, (a) => a.rows.items)),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(ledger) => <StockLedgerTable ledger={ledger} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} />}
    </ReportViewer>
  );
}

/** Reports → Stock ledger (OperationalReports.md §2.6; C12 plan E-C12-7). */
export default function StockLedgerPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="stock-ledger" title="Stock ledger" subtitle="stock movements with opening, running and closing pieces, weights and value.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
