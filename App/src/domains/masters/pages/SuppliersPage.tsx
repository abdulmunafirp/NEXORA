import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { PartyMasterWorkspace } from '../components/PartyMasterWorkspace';

/** Masters → Suppliers and karigars (PartyMaster.md §1.10): suppliers, karigars (job workers) and parties that are both. */
export default function SuppliersPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Suppliers and karigars" titleExtra={<ScreenHelpButton />} subtitle="Suppliers, bullion dealers, service providers and karigars of the active company." />
      <PartyMasterWorkspace side="Supplier" />
    </div>
  );
}
