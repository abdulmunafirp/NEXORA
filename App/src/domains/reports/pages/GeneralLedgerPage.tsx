import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LedgerScreen } from '../components/viewer/LedgerScreen';
import { LedgerRangeFields } from '../components/viewer/ledgerFields';
import { hasLedgerRange } from '../models/reportOptions';
import { AccountField, BranchField } from '../components/viewer/ParamFields';
import { ReportShell } from '../components/viewer/ReportShell';
import { defaultPeriods } from '../models/drillDown';
import type { ReportForm } from '../models/reportModels';

const SPEC = {
  report: 'general-ledger' as const,
  keys: ['periodFrom', 'periodTo', 'from', 'to', 'accountIds', 'unitIds'],
  complete: hasLedgerRange,
  defaults: defaultPeriods,
};

function Screen({ form }: { readonly form: ReportForm }) {
  return (
    <LedgerScreen form={form} spec={SPEC} showAccount fields={(params, onChange) => (
      <>
        <LedgerRangeFields form={form} params={params} onChange={onChange} />
        <AccountField form={form} params={params} onChange={onChange} multiple />
        <BranchField form={form} params={params} onChange={onChange} />
      </>
    )} />
  );
}

/** Reports → General ledger (FinancialReports.md §1.6; C6 plan §2.2). Replaces the Accounting Engine general ledger (P3-Q4). */
export default function GeneralLedgerPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="general-ledger" title="General ledger" subtitle="postings of every account (or the chosen ones) with opening, running and closing balances.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
