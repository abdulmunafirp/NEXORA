import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { AgeingScreen } from '../components/subledger/AgeingScreen';
import { ReportShell } from '../components/viewer/ReportShell';
import { LEDGERS } from '../models/registerOptions';

/** Reports → Payable ageing (RegistersAndSubledgerReports.md §1.3; C6 plan §2.5). */
export default function PayableAgeingPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="payable-ageing" title="Payable ageing" subtitle="open supplier items at a date in ageing buckets, reconciled with the payable control accounts.">
      {(form) => <AgeingScreen config={LEDGERS.payable} form={form} />}
    </ReportShell>
  );
}
