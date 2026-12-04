import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PartyStatementScreen } from '../components/subledger/PartyStatementScreen';
import { ReportShell } from '../components/viewer/ReportShell';
import { LEDGERS } from '../models/registerOptions';

/** Reports → Supplier statement: the party statement on the payable ledger, credit-positive (RegistersAndSubledgerReports.md §1.4; C6 plan §2.5). */
export default function SupplierStatementPage() {
  return (
    <ReportShell help={<ScreenHelpButton />} report="payable-statement" title="Supplier statement" subtitle="a supplier's opening balance, transactions, allocations, closing balance and open items.">
      {(form) => <PartyStatementScreen config={LEDGERS.payable} form={form} />}
    </ReportShell>
  );
}
