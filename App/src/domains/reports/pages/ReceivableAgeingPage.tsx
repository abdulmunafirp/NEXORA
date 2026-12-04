import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { AgeingScreen } from '../components/subledger/AgeingScreen';
import { ReportShell } from '../components/viewer/ReportShell';
import { LEDGERS } from '../models/registerOptions';

/** Reports → Receivable ageing (RegistersAndSubledgerReports.md §1.3; C6 plan §2.5). */
export default function ReceivableAgeingPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="receivable-ageing" title="Receivable ageing" subtitle="open customer items at a date in ageing buckets, reconciled with the receivable control accounts.">
      {(form) => <AgeingScreen config={LEDGERS.receivable} form={form} />}
    </ReportShell>
  );
}
