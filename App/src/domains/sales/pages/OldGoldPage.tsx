import { Tabs } from 'antd';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { MetalBalances } from '../components/oldgold/MetalBalances';
import { OldGoldWorkspace } from '../components/oldgold/OldGoldWorkspace';
import { ReturnsWorkspace } from '../components/oldgold/returns/ReturnsWorkspace';

/** Sales → Old gold (OldGoldExchange.md §1, §3): receipts, the customers' metal balances and balance returns. */
export default function OldGoldPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Old gold" titleExtra={<ScreenHelpButton />}
        subtitle="Old gold bought from customers at today's fine rate: paid out, or kept as metal credit for a new order; received into stock as lots." />
      <Tabs destroyOnHidden items={[
        { key: 'receipts', label: 'Receipts', children: <OldGoldWorkspace /> },
        { key: 'balances', label: 'Metal balances', children: <MetalBalances /> },
        { key: 'returns', label: 'Returns', children: <ReturnsWorkspace /> },
      ]} />
    </div>
  );
}
