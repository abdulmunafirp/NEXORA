import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LedgerScreen } from '../components/viewer/LedgerScreen';
import { LedgerRangeFields } from '../components/viewer/ledgerFields';
import { hasLedgerRange } from '../models/reportOptions';
import { AccountField, BranchField } from '../components/viewer/ParamFields';
import { PartyField } from '../components/viewer/PartyField';
import { ReportShell } from '../components/viewer/ReportShell';
import { defaultPeriods } from '../models/drillDown';
import type { LedgerReport, ReportForm } from '../models/reportModels';
import { single, type ReportParams } from '../models/reportParams';

const SPEC = {
  report: 'account-ledger' as const,
  keys: ['accountId', 'partyId', 'periodFrom', 'periodTo', 'from', 'to', 'unitIds'],
  complete: (p: ReportParams) => single(p, 'accountId') !== undefined && hasLedgerRange(p),
  defaults: defaultPeriods,
};

/** Name of the filtered party from the answer's lines (the search list may not contain it). */
const partyLabel = (data: LedgerReport | null) => data?.lines.items.find((l) => l.partyId === data.partyId)?.partyName ?? undefined;

function Screen({ form }: { readonly form: ReportForm }) {
  return (
    <LedgerScreen form={form} spec={SPEC} showAccount={false} fields={(params, onChange, data) => (
      <>
        <AccountField form={form} params={params} onChange={onChange} multiple={false} />
        <LedgerRangeFields form={form} params={params} onChange={onChange} />
        <PartyField report="account-ledger" params={params} onChange={onChange} chosenLabel={partyLabel(data)} />
        <BranchField form={form} params={params} onChange={onChange} />
      </>
    )} />
  );
}

/** Reports → Account ledger (FinancialReports.md §1.6; C6 plan §2.2): one account, optional party filter; drill target of the statements. */
export default function AccountLedgerPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="account-ledger" title="Account ledger" subtitle="postings of one account, optionally of one customer or supplier, with running balance.">
      {(form) => <Screen form={form} />}
    </ReportShell>
  );
}
