import dayjs from 'dayjs';
import { useState } from 'react';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { KarigarEntriesDrawer } from '../components/opreports/KarigarEntriesDrawer';
import { karigarMetalExport } from '../components/opreports/stockExport';
import { KarigarMetalTable } from '../components/opreports/karigarMetalTable';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { chosenText, karigarOptions, metalOptions } from '../components/opreports/stockOptions';
import { MultiSelectField, SelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { AsOfField, BranchField, IncludeZeroField } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { loadedData, useScreenExport } from '../hooks/usePagedReport';
import { useReportScreen } from '../hooks/useReportScreen';
import type { ReportForm } from '../models/reportModels';
import { many, single, toSearch, type ReportParams } from '../models/reportParams';
import type { KarigarMetal, KarigarMetalRow } from '../models/stockReportModels';

const SPEC = {
  report: 'karigar-metal' as const,
  keys: ['asOf', 'partyId', 'metalIds', 'includeZero', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'asOf') !== undefined,
  defaults: (): ReportParams => ({ asOf: dayjs().format('YYYY-MM-DD') }),
  autoRun: true,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <AsOfField params={params} onChange={onChange} />
      <SelectField name="partyId" label="Karigar" options={karigarOptions(form)} placeholder="All karigars" params={params} onChange={onChange} />
      <MultiSelectField name="metalIds" label="Metals" options={metalOptions(form)} params={params} onChange={onChange} />
      <IncludeZeroField params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

/** The drawer's range: the start of the company's financial year of the as-of date (else one year back) to the as-of date, with the report's branches and metals. */
function entriesQuery(form: ReportForm, applied: ReportParams): URLSearchParams {
  const asOf = single(applied, 'asOf') ?? dayjs().format('YYYY-MM-DD');
  const year = form.years.find((y) => y.startDate <= asOf && y.endDate >= asOf);
  const from = year?.startDate ?? dayjs(asOf).subtract(1, 'year').add(1, 'day').format('YYYY-MM-DD');
  return toSearch({ from, to: asOf, unitIds: many(applied, 'unitIds'), metalIds: many(applied, 'metalIds') });
}

function Screen({ form }: { readonly form: ReportForm }) {
  const screen = useReportScreen<KarigarMetal>(SPEC, form);
  const data = loadedData(screen);
  const [open, setOpen] = useState<KarigarMetalRow | null>(null);
  const extras = [chosenText(karigarOptions(form), many(screen.applied, 'partyId'), 'Karigar'), chosenText(metalOptions(form), many(screen.applied, 'metalIds'), 'Metals')];
  const control = useScreenExport({ form, report: SPEC.report, screen, data, extras: [...extras.filter((t) => t !== ''), ...operationalExtras(data?.meta)], build: karigarMetalExport });
  return (
    <>
      <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
        {(k) => <KarigarMetalTable data={k} onOpen={setOpen} />}
      </ReportViewer>
      <KarigarEntriesDrawer partyId={open?.partyId ?? null} title={`Metal entries · ${open?.partyName ?? ''}`} query={entriesQuery(form, screen.applied)} onClose={() => setOpen(null)} />
    </>
  );
}

/** Reports → Karigar metal balances (OperationalReports.md §2.7; C12 plan E-C12-7). */
export default function KarigarMetalPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="karigar-metal" title="Karigar metal balances" subtitle="fine metal with or owed to each karigar, owed value and the age of open issues.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
