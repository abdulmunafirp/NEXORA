import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { SupplierPaymentsWorkspace } from '../components/SupplierPaymentsWorkspace';

/** Purchasing → Supplier payments (SupplierPayments.md §1.1–§1.7). */
export default function SupplierPaymentsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Supplier payments" titleExtra={<ScreenHelpButton />}
        subtitle="Payments to suppliers and karigars: settle their open bills (with early payment discount) or pay an advance; posted to the accounts." />
      <SupplierPaymentsWorkspace />
    </div>
  );
}
