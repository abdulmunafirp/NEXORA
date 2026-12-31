import { Alert, Segmented } from 'antd';
import { useState } from 'react';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { BoardRateChart, BoardRateTables } from '../components/opreports/boardRateChart';
import { BoardRateDaysTable } from '../components/opreports/boardRateDays';
import { operationalExtras } from '../components/opreports/operationalScreen';
import { boardRateExport } from '../components/opreports/stockExport';
import { chosenText, defaultMetalId, metalOptions, purityOptions } from '../components/opreports/stockOptions';
import { MultiSelectField, SelectField } from '../components/registers/registerFields';
import { ExportMenu } from '../components/viewer/ExportMenu';
import { DateRangeFields } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { ReportViewer } from '../components/viewer/ReportViewer';
import { loadedData, useScreenExport } from '../hooks/usePagedReport';
import { useReportScreen } from '../hooks/useReportScreen';
import { defaultOperationalDates } from '../models/drillDown';
import type { ReportForm } from '../models/reportModels';
import { many, single, type ReportParams } from '../models/reportParams';
import type { BoardRateHistory } from '../models/stockReportModels';

const complete = (p: ReportParams) => single(p, 'from') !== undefined && single(p, 'to') !== undefined && single(p, 'metalId') !== undefined;

const KEYS = ['from', 'to', 'metalId', 'purityIds'];

function specOf(form: ReportForm) {
  const metalId = defaultMetalId(form);
  return { report: 'board-rate-history' as const, keys: KEYS, complete, autoRun: true,
    defaults: (f: ReportForm): ReportParams => ({ ...defaultOperationalDates(f), ...(metalId ? { metalId } : {}) }) };
}

function Fields({ form, params, onChange }: { readonly form: ReportForm; readonly params: ReportParams; readonly onChange: (p: ReportParams) => void }) {
  return (
    <>
      <DateRangeFields params={params} onChange={onChange} />
      <SelectField name="metalId" label="Metal" options={metalOptions(form)} params={params} onChange={onChange} />
      <MultiSelectField name="purityIds" label="Purities" options={purityOptions(form, single(params, 'metalId'))} placeholder="All purities" params={params} onChange={onChange} />
    </>
  );
}

function Result({ history }: { readonly history: BoardRateHistory }) {
  const [view, setView] = useState<'chart' | 'table'>('chart');
  return (
    <div className="flex flex-col gap-4">
      <Segmented className="self-start" value={view} onChange={(v) => setView(v as 'chart' | 'table')} aria-label="Show rates as chart or table"
        options={[{ value: 'chart', label: 'Chart' }, { value: 'table', label: 'Table' }]} />
      {view === 'chart' ? <BoardRateChart history={history} /> : <BoardRateDaysTable history={history} />}
      <BoardRateTables history={history} />
    </div>
  );
}

function Screen({ form }: { readonly form: ReportForm }) {
  const spec = specOf(form);
  const screen = useReportScreen<BoardRateHistory>(spec, form);
  const data = loadedData(screen);
  const extras = [chosenText(metalOptions(form), many(screen.applied, 'metalId'), 'Metal'), chosenText(purityOptions(form), many(screen.applied, 'purityIds'), 'Purities')];
  const control = useScreenExport({ form, report: spec.report, screen, data, extras: [...extras.filter((t) => t !== ''), ...operationalExtras(data?.meta)], build: boardRateExport });
  return (
    <ReportViewer form={form} screen={screen} fields={<Fields form={form} params={screen.draft} onChange={screen.setDraft} />} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(history) => <Result history={history} />}
    </ReportViewer>
  );
}

function NoMetals() {
  return <Alert type="info" showIcon message="No metals yet" description="This company has no metals. Add them in Inventory › Metals and enter board rates; the history then appears here." />;
}

/** Reports → Board-rate history (OperationalReports.md §2.8; C12 plan E-C12-7). */
export default function BoardRateHistoryPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="board-rate-history" title="Board-rate history" subtitle="the rate in force at the end of each day per purity, with every rate change.">
      {(form) => (metalOptions(form).length > 0 ? <Screen form={form} /> : <NoMetals />)}
    </ReportShell>
  );
}
