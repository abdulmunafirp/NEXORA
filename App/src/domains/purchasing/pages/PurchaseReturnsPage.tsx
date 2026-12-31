import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { PurchaseReturnsWorkspace } from '../components/returns/PurchaseReturnsWorkspace';

/** Purchasing → Purchase returns (SupplierBills.md §2). */
export default function PurchaseReturnsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Purchase returns" titleExtra={<ScreenHelpButton />}
        subtitle="Debit notes against posted supplier bills: stock goes back to the supplier and the bill's payable is reduced, with the GST reversed at the bill's rates." />
      <PurchaseReturnsWorkspace />
    </div>
  );
}
