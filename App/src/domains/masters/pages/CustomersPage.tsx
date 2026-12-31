import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { PartyMasterWorkspace } from '../components/PartyMasterWorkspace';

/** Masters → Customers (PartyMaster.md §1.10): customers and parties that are both, walk-in customers. */
export default function CustomersPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Customers" titleExtra={<ScreenHelpButton />} subtitle="Customers of the active company with tax details, addresses, terms, control accounts and KYC." />
      <PartyMasterWorkspace side="Customer" />
    </div>
  );
}
