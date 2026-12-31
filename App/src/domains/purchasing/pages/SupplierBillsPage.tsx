import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { SupplierBillsWorkspace } from '../components/SupplierBillsWorkspace';

/** Purchasing → Supplier bills (SupplierBills.md §1.2–§1.11). */
export default function SupplierBillsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Supplier bills" titleExtra={<ScreenHelpButton />}
        subtitle="Bills of suppliers and karigars: metal, jewellery, stones and services with GST, received into stock and posted to the accounts." />
      <SupplierBillsWorkspace />
    </div>
  );
}
