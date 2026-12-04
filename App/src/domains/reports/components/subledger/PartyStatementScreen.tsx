import { Alert, Typography } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { loadedData, useScreenExport } from '../../hooks/usePagedReport';
import { useReportScreen } from '../../hooks/useReportScreen';
import { defaultYearToDate } from '../../models/drillDown';
import type { PartyStatement } from '../../models/registerModels';
import type { LedgerConfig } from '../../models/registerOptions';
import type { ReportForm } from '../../models/reportModels';
import { single, toSearch, type ReportParams } from '../../models/reportParams';
import { ExportMenu } from '../viewer/ExportMenu';
import { BranchField, DateRangeFields } from '../viewer/ParamFields';
import { PartyField } from '../viewer/PartyField';
import { ReportViewer } from '../viewer/ReportViewer';
import { StatementAllocations, StatementOpenItems, StatementSummary, StatementTransactions } from './statementTables';
import { statementExport } from './subledgerExport';

const KEYS = ['partyId', 'from', 'to', 'unitIds'];
const complete = (p: ReportParams) => ['partyId', 'from', 'to'].every((k) => single(p, k) !== undefined);

/** For a party of type Both: the same statement on the other ledger (with that ledger's view permission). */
function OtherLedger({ config, statement, params }: { readonly config: LedgerConfig; readonly statement: PartyStatement; readonly params: ReportParams }) {
  const { has } = usePermissions();
  if (statement.partyType !== 'Both' || !has(config.other.permission)) return null;
  return <Link to={`${config.other.route}?${toSearch(params)}`}>{config.other.label}</Link>;
}

function Body({ config, statement, params }: { readonly config: LedgerConfig; readonly statement: PartyStatement; readonly params: ReportParams }) {
  const [journalId, setJournalId] = useState<string | null>(null);
  return (
    <>
      {statement.settingsFallback && <Alert type="warning" showIcon message="The company's ageing settings could not be read; the default buckets are used." />}
      <StatementSummary statement={statement} />
      <OtherLedger config={config} statement={statement} params={params} />
      <StatementTransactions statement={statement} onOpen={setJournalId} />
      <Typography.Text strong>Allocations in the range</Typography.Text>
      <StatementAllocations statement={statement} />
      <Typography.Text strong>Open items at the end date</Typography.Text>
      <StatementOpenItems statement={statement} />
      {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
    </>
  );
}

/** Customer / supplier statement (RegistersAndSubledgerReports.md §1.4; C6 plan §2.5): printable in the statement layout. */
export function PartyStatementScreen({ config, form }: { readonly config: LedgerConfig; readonly form: ReportForm }) {
  const screen = useReportScreen<PartyStatement>({ report: config.statement, keys: KEYS, complete, defaults: defaultYearToDate }, form);
  const data = loadedData(screen);
  const control = useScreenExport({
    form, report: config.statement, screen, data, orientation: 'portrait', build: statementExport,
    extras: data ? [`${config.party}: ${data.partyCode} ${data.partyName}`] : [],
  });
  const fields = (
    <>
      <PartyField report={config.statement} label={config.party} placeholder={`Choose a ${config.party.toLowerCase()}`} required params={screen.draft} onChange={screen.setDraft}
        chosenLabel={data && data.partyId === single(screen.draft, 'partyId') ? `${data.partyCode} ${data.partyName}` : undefined} />
      <DateRangeFields params={screen.draft} onChange={screen.setDraft} />
      <BranchField form={form} params={screen.draft} onChange={screen.setDraft} />
    </>
  );
  return (
    <ReportViewer form={form} screen={screen} fields={fields} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(statement) => <Body config={config} statement={statement} params={screen.applied} />}
    </ReportViewer>
  );
}
