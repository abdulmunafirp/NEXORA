import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { KarigarMetalWorkspace } from '../components/jobwork/KarigarMetalWorkspace';

/** Purchasing → Karigar metal (KarigarJobWork.md §2.4). */
export default function KarigarMetalPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Karigar metal" titleExtra={<ScreenHelpButton />}
        subtitle="Fine metal each karigar holds (Dr) or is owed (Cr), by branch and metal, with the ledger of every issue, return and receipt." />
      <KarigarMetalWorkspace />
    </div>
  );
}
