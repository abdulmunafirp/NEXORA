import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { Descriptions } from 'antd';
import { CheckBanner } from '../components/viewer/CheckBanner';
import { ReportShell } from '../components/viewer/ReportShell';
import { StatementScreen } from '../components/viewer/StatementScreen';
import { BalanceSheetFields } from '../components/viewer/statementFields';
import { defaultAsOf } from '../models/drillDown';
import { formatStatementAmount } from '../models/reportFormat';
import type { BalanceSheet, ReportForm } from '../models/reportModels';
import { single } from '../models/reportParams';

const SPEC = {
  report: 'balance-sheet' as const,
  keys: ['asOf', 'unitIds', 'level', 'comparative', 'includeZero'],
  complete: (p: Parameters<typeof single>[0]) => single(p, 'asOf') !== undefined,
  defaults: defaultAsOf,
};

function Summary({ data }: { readonly data: BalanceSheet }) {
  return (
    <>
      <CheckBanner passed={data.checkPassed} difference={data.check} />
      <Descriptions size="small" bordered column={{ xs: 1, md: 2 }} items={[
        { label: 'Current profit (not yet closed)', children: <span className="tabular-nums">{formatStatementAmount(data.currentProfit)}</span> },
        { label: 'Check line', children: <span className="tabular-nums">{formatStatementAmount(data.check)}</span> },
      ]} />
    </>
  );
}

function notes(data: BalanceSheet): string[] {
  return [data.checkPassed ? 'Balanced: the check line is zero.' : `Does not balance by ${formatStatementAmount(data.check)}.`];
}

function Screen({ form }: { readonly form: ReportForm }) {
  return (
    <StatementScreen<BalanceSheet> form={form} spec={SPEC}
      fields={(params, onChange) => <BalanceSheetFields form={form} params={params} onChange={onChange} />}
      summary={(data) => <Summary data={data} />} notes={notes} />
  );
}

/** Reports → Balance sheet (FinancialReports.md §1.4; C6 plan §2.2). */
export default function BalanceSheetPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="balance-sheet" title="Balance sheet" subtitle="assets, liabilities and equity as of a date; the check line is never plugged.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
