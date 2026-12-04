import { useState } from 'react';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { JournalRegisterTable } from '../components/registers/journalRegisterTable';
import { journalRegisterExport } from '../components/registers/registerExport';
import { MultiSelectField, TextField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { allPages, usePagedReportScreen, useScreenExport } from '../hooks/usePagedReport';
import { defaultDates } from '../models/drillDown';
import { JOURNAL_TYPES, type JournalRegister, type RegisterRow } from '../models/registerModels';
import { listText, valueOptions } from '../models/registerOptions';
import type { ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'journal-register' as const,
  keys: ['from', 'to', 'types', 'sourceModules', 'numberFrom', 'numberTo', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined,
  defaults: defaultDates,
};

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <MultiSelectField name="types" label="Journal types" options={valueOptions(JOURNAL_TYPES)} params={params} onChange={onChange} />
      <MultiSelectField name="sourceModules" label="Source modules" options={[]} placeholder="All (type a module)" tags params={params} onChange={onChange} />
      <TextField name="numberFrom" label="Number from" params={params} onChange={onChange} />
      <TextField name="numberTo" label="Number to" params={params} onChange={onChange} />
      <BranchField form={form} params={params} onChange={onChange} />
    </>
  );
}

const extrasOf = (p: ReportParams) => [listText(p, 'types', 'Types'), listText(p, 'sourceModules', 'Source modules'),
  single(p, 'numberFrom') || single(p, 'numberTo') ? `Numbers ${single(p, 'numberFrom') ?? '…'} – ${single(p, 'numberTo') ?? '…'}` : ''].filter((t) => t !== '');

function Screen({ form }: { readonly form: ReportForm }) {
  const { screen, paging, data } = usePagedReportScreen<JournalRegister>(SPEC, form);
  const [journalId, setJournalId] = useState<string | null>(null);
  const control = useScreenExport({
    form, report: SPEC.report, screen, data, extras: extrasOf(screen.applied),
    build: async (d) => journalRegisterExport(d, await allPages<JournalRegister, RegisterRow>(SPEC.report, screen.applied, d.journals.totalCount, (a) => a.journals.items)),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(register) => (
        <>
          <JournalRegisterTable register={register} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} onOpen={setJournalId} />
          {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
        </>
      )}
    </ReportViewer>
  );
}

/** Reports → Journal register (RegistersAndSubledgerReports.md §1.1; C6 plan §2.5). */
export default function JournalRegisterPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="journal-register" title="Journal register" subtitle="posted journals of a date range with status, source and totals.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
