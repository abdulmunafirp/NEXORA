import { useState, type ReactNode } from 'react';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAppliedParams } from '../../hooks/useReportData';
import { useReportExport } from '../../hooks/useReportExport';
import { useReportScreen, type ReportScreenSpec } from '../../hooks/useReportScreen';
import { LEDGER_EXPORT_PAGE_SIZE, LEDGER_PAGE_SIZE, type LedgerReport, type LedgerReportLine, type ReportForm, type ReportKey } from '../../models/reportModels';
import { toSearch, type ReportParams } from '../../models/reportParams';
import { reportService } from '../../services/reportService';
import { ExportMenu } from './ExportMenu';
import { ledgerExport } from './ledgerExport';
import { LedgerAccounts, LedgerLines } from './ledgerTable';
import { ReportViewer } from './ReportViewer';
import { describeParams } from '../../models/reportOptions';

/** Every line of the applied parameters, page by page (the server's line cap already held for the screen). */
async function allLines(report: ReportKey, params: ReportParams, total: number): Promise<LedgerReportLine[]> {
  const lines: LedgerReportLine[] = [];
  for (let page = 1; (page - 1) * LEDGER_EXPORT_PAGE_SIZE < total; page += 1) {
    const query = toSearch({ ...params, pageNumber: String(page), pageSize: String(LEDGER_EXPORT_PAGE_SIZE) });
    const answer = await reportService.run<LedgerReport>(report, query);
    lines.push(...answer.lines.items);
  }
  return lines;
}

/** The page of the ledger; back to page 1 whenever the parameters change. */
function usePage(appliedKey: string) {
  const [state, setState] = useState({ key: appliedKey, page: 1 });
  const page = state.key === appliedKey ? state.page : 1;
  return { page, setPage: (next: number) => setState({ key: appliedKey, page: next }) };
}

interface LedgerScreenProps {
  readonly form: ReportForm;
  readonly spec: Omit<ReportScreenSpec, 'extra'>;
  readonly fields: (params: ReportParams, onChange: (params: ReportParams) => void, data: LedgerReport | null) => ReactNode;
  readonly showAccount: boolean;
}

function useLedgerScreen({ form, spec }: Pick<LedgerScreenProps, 'form' | 'spec'>, page: { readonly page: number }) {
  const screen = useReportScreen<LedgerReport>({ ...spec, extra: { pageNumber: String(page.page), pageSize: String(LEDGER_PAGE_SIZE) } }, form);
  const data = screen.data.state.phase === 'loaded' ? screen.data.state.data : null;
  const control = useReportExport({
    report: spec.report, params: screen.applied, unitIds: screen.unitIds, companyName: form.company.name, orientation: 'landscape', ready: data !== null,
    criteria: [...describeParams(form, screen.applied, () => ''), data ? `Data as of ${formatDateTime(data.meta.dataAsOf)}` : ''].filter((c) => c !== ''),
    build: async () => {
      if (!data) throw new Error('Run the report first.');
      return ledgerExport(data, await allLines(spec.report, screen.applied, data.lines.totalCount), []);
    },
  });
  return { screen, data, control };
}

/** General / Account Ledger: accounts with opening and closing, paged lines with running balance, journal drill, export. */
export function LedgerScreen({ form, spec, fields, showAccount }: LedgerScreenProps) {
  const paging = usePage(toSearch(useAppliedParams(spec.keys).applied).toString());
  const { screen, data, control } = useLedgerScreen({ form, spec }, paging);
  const [journalId, setJournalId] = useState<string | null>(null);
  return (
    <ReportViewer form={form} screen={screen} fields={fields(screen.draft, screen.setDraft, data)} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(ledger) => (
        <>
          <LedgerAccounts accounts={ledger.accounts} />
          <LedgerLines ledger={ledger} showAccount={showAccount} loading={screen.data.state.phase === 'loading'} page={paging.page} onPage={paging.setPage} onOpenJournal={setJournalId} />
          {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
        </>
      )}
    </ReportViewer>
  );
}
