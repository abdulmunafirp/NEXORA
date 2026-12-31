import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { ReceiptsWorkspace } from '../components/receipts/ReceiptsWorkspace';

/** Sales → Receipts (SalesReturnsAndReceipts.md §2 – §3). */
export default function ReceiptsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Receipts and refunds" titleExtra={<ScreenHelpButton />}
        subtitle="Money received from customers against their invoices (the rest on account), and refunds of advances and credit notes." />
      <ReceiptsWorkspace />
    </div>
  );
}
