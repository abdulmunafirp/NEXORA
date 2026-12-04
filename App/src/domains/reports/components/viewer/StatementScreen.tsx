import { Tag, Typography } from 'antd';
import type { ReactNode } from 'react';
import { useReportExport } from '../../hooks/useReportExport';
import { useReportScreen, type ReportScreenSpec } from '../../hooks/useReportScreen';
import { accountLedgerUrl } from '../../models/drillDown';
import type { ReportForm, StatementReport } from '../../models/reportModels';
import { describeParams } from '../../models/reportOptions';
import { single, type ReportParams } from '../../models/reportParams';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { UnclassifiedNotice } from './CheckBanner';
import { ExportMenu } from './ExportMenu';
import { ReportViewer } from './ReportViewer';
import { statementExport } from './statementRows';
import { ComparativeNote, StatementTable } from './StatementTable';

export interface StatementScreenProps<T extends StatementReport> {
  readonly form: ReportForm;
  readonly spec: ReportScreenSpec;
  readonly fields: (params: ReportParams, onChange: (params: ReportParams) => void) => ReactNode;
  /** Check banner, key figures and notes above the table. */
  readonly summary: (data: T) => ReactNode;
  /** Check / reconciliation notes of the export. */
  readonly notes: (data: T) => readonly string[];
}

function LayoutTag({ data }: { readonly data: StatementReport }) {
  return (
    <Typography.Text type="secondary">
      Layout: {data.layout.name} (version {data.layout.version}){data.layout.isCompanyLayout && <Tag color="blue" className="ml-2">Company layout</Tag>}
    </Typography.Text>
  );
}

/** A statement screen (P&L, Balance Sheet, Cash Flow): viewer, summary, unclassified warning, table, export. */
export function StatementScreen<T extends StatementReport>({ form, spec, fields, summary, notes }: StatementScreenProps<T>) {
  const screen = useReportScreen<T>(spec, form);
  const data = screen.data.state.phase === 'loaded' ? screen.data.state.data : null;
  const drill = (accountId: string) => accountLedgerUrl(form, screen.applied, accountId);
  const control = useReportExport({
    report: spec.report, params: screen.applied, unitIds: screen.unitIds, companyName: form.company.name,
    criteria: [...describeParams(form, screen.applied), data ? `Layout ${data.layout.name} v${data.layout.version}` : '', data ? `Data as of ${formatDateTime(data.meta.dataAsOf)}` : ''].filter((c) => c !== ''),
    orientation: single(screen.applied, 'columns') === 'branch' ? 'landscape' : 'portrait', ready: data !== null,
    build: () => (data ? Promise.resolve(statementExport(data, notes(data))) : Promise.reject(new Error('Run the report first.'))),
  });
  return (
    <ReportViewer form={form} screen={screen} fields={fields(screen.draft, screen.setDraft)} actions={<ExportMenu control={control} />} meta={(d) => d.meta}>
      {(d) => (
        <>
          <LayoutTag data={d} />
          {summary(d)}
          <ComparativeNote report={d} />
          <UnclassifiedNotice accounts={d.unclassified} />
          <StatementTable report={d} drill={drill} />
        </>
      )}
    </ReportViewer>
  );
}
