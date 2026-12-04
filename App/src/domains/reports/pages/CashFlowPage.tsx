import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { CheckCircleTwoTone, CloseCircleTwoTone } from '@ant-design/icons';
import { Descriptions } from 'antd';
import { AccountList, CheckBanner } from '../components/viewer/CheckBanner';
import { ReportShell } from '../components/viewer/ReportShell';
import { StatementScreen } from '../components/viewer/StatementScreen';
import { PeriodStatementFields } from '../components/viewer/statementFields';
import { hasPeriods, STATEMENT_KEYS } from '../models/reportOptions';
import { defaultPeriods } from '../models/drillDown';
import { formatStatementAmount } from '../models/reportFormat';
import type { CashFlow, ReportForm } from '../models/reportModels';

const SPEC = { report: 'cash-flow' as const, keys: STATEMENT_KEYS, complete: hasPeriods, defaults: defaultPeriods };

const figure = (value: number) => <span className="tabular-nums">{formatStatementAmount(value)}</span>;

function CashBlock({ data }: { readonly data: CashFlow }) {
  const tick = data.cashReconciles ? <CheckCircleTwoTone twoToneColor="#52c41a" /> : <CloseCircleTwoTone twoToneColor="#ff4d4f" />;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 4 }} items={[
      { label: 'Opening cash', children: figure(data.openingCash) },
      { label: 'Cash movement', children: figure(data.cashMovement) },
      { label: 'Closing cash', children: <b>{figure(data.closingCash)}</b> },
      { label: 'Cash reconciles', children: <span className="flex items-center gap-2">{tick}{data.cashReconciles ? 'Yes' : 'No'}</span> },
    ]} />
  );
}

function Summary({ data }: { readonly data: CashFlow }) {
  return (
    <>
      <CheckBanner passed={data.checkPassed} difference={data.check} />
      <CashBlock data={data} />
      {data.notInCashFlow.length > 0 && <AccountList title={`Not in cash flow (${data.notInCashFlow.length} accounts of the None category moved; a cash effect of theirs shows as a check difference)`} accounts={data.notInCashFlow} />}
    </>
  );
}

function notes(data: CashFlow): string[] {
  return [
    data.checkPassed ? 'Balanced: the check line is zero.' : `Does not balance by ${formatStatementAmount(data.check)}.`,
    `Opening cash ${formatStatementAmount(data.openingCash)} + cash movement ${formatStatementAmount(data.cashMovement)} = closing cash ${formatStatementAmount(data.closingCash)}${data.cashReconciles ? '' : ' (does not reconcile)'}.`,
  ];
}

function Screen({ form }: { readonly form: ReportForm }) {
  return (
    <StatementScreen<CashFlow> form={form} spec={SPEC}
      fields={(params, onChange) => <PeriodStatementFields form={form} params={params} onChange={onChange} />}
      summary={(data) => <Summary data={data} />} notes={notes} />
  );
}

/** Reports → Cash flow (indirect method; FinancialReports.md §1.5a; C6 plan §2.2). */
export default function CashFlowPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="cash-flow" title="Cash flow" subtitle="cash flow by the indirect method over whole periods; the check line is never plugged.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
