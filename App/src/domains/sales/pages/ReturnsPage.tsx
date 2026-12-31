import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { ReturnsWorkspace } from '../components/returns/ReturnsWorkspace';

/** Sales → Returns (SalesReturnsAndReceipts.md §5 – §6). */
export default function ReturnsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Sales returns" titleExtra={<ScreenHelpButton />}
        subtitle="Pieces taken back against a posted invoice: a GST credit note at the invoice's own figures, refunded or kept as credit, and the pieces back in stock." />
      <ReturnsWorkspace />
    </div>
  );
}
