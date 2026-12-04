import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { Descriptions } from 'antd';
import { ReportShell } from '../components/viewer/ReportShell';
import { StatementScreen } from '../components/viewer/StatementScreen';
import { PeriodStatementFields } from '../components/viewer/statementFields';
import { hasPeriods, STATEMENT_KEYS } from '../models/reportOptions';
import { defaultPeriods } from '../models/drillDown';
import { formatStatementAmount } from '../models/reportFormat';
import type { ProfitAndLoss, ReportForm } from '../models/reportModels';

const SPEC = { report: 'profit-and-loss' as const, keys: STATEMENT_KEYS, complete: hasPeriods, defaults: defaultPeriods };

function Summary({ data }: { readonly data: ProfitAndLoss }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }} items={[
      { label: 'Net profit', children: <b className="tabular-nums">{formatStatementAmount(data.netProfit)}</b> },
      ...(data.comparative?.available ? [{ label: 'Comparative net profit', children: <span className="tabular-nums">{formatStatementAmount(data.comparative.netProfit)}</span> }] : []),
    ]} />
  );
}

function Screen({ form }: { readonly form: ReportForm }) {
  return (
    <StatementScreen<ProfitAndLoss> form={form} spec={SPEC}
      fields={(params, onChange) => <PeriodStatementFields form={form} params={params} onChange={onChange} />}
      summary={(data) => <Summary data={data} />}
      notes={(data) => [`Net profit ${formatStatementAmount(data.netProfit)}`]} />
  );
}

/** Reports → Profit and loss (FinancialReports.md §1.5; C6 plan §2.2). */
export default function ProfitAndLossPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="profit-and-loss" title="Profit and loss" subtitle="income and expenses over whole periods from the company's statement layout.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
