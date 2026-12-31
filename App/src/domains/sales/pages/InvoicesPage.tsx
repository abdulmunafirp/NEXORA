import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { InvoicesWorkspace } from '../components/invoices/InvoicesWorkspace';

/** Sales → Invoices (SalesInvoices.md §5). */
export default function InvoicesPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Invoices" titleExtra={<ScreenHelpButton />}
        subtitle="GST tax invoices of tagged pieces at the day's board rate: split payment, approval of large discounts, stock issue and COGS." />
      <InvoicesWorkspace />
    </div>
  );
}
