import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { JobWorkWorkspace } from '../components/jobwork/JobWorkWorkspace';

/** Purchasing → Job work (KarigarJobWork.md §2). */
export default function JobWorkPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Job work" titleExtra={<ScreenHelpButton />}
        subtitle="Orders to karigars, the metal issued to and returned by them, and the finished pieces they deliver." />
      <JobWorkWorkspace />
    </div>
  );
}
