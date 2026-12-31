import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { OrdersWorkspace } from '../components/OrdersWorkspace';

/** Sales → Orders (SalesOrders.md §5). */
export default function OrdersPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Orders" titleExtra={<ScreenHelpButton />}
        subtitle="Custom and repair orders of your customers: estimates at the day's gold rate, rate locks, design photos and delivery." />
      <OrdersWorkspace />
    </div>
  );
}
