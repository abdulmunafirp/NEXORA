import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PartyStatementScreen } from '../components/subledger/PartyStatementScreen';
import { ReportShell } from '../components/viewer/ReportShell';
import { LEDGERS } from '../models/registerOptions';

/** Reports → Customer statement: the party statement on the receivable ledger (RegistersAndSubledgerReports.md §1.4; C6 plan §2.5). */
export default function CustomerStatementPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="receivable-statement" title="Customer statement" subtitle="a customer's opening balance, transactions, allocations, closing balance and open items.">
      {(form) => <PartyStatementScreen config={LEDGERS.receivable} form={form} />}
    </ReportShell>
  );
}
