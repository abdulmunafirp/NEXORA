import { EditOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton, Tabs } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { EnterRatesDrawer } from '../components/rates/EnterRatesDrawer';
import { RateHistoryTab } from '../components/rates/RateHistoryTab';
import { TodayRatesGrid } from '../components/rates/TodayRatesGrid';
import { InventoryPermissions, metalsOfToday } from '../models/inventoryModels';
import { boardRateService } from '../services/inventoryService';

function useBoardRateData() {
  return useAsyncData(async (signal) => {
    const today = await boardRateService.today(signal);
    return { today, metals: metalsOfToday(today) };
  }, []);
}

/** Inventory → Board rates (BoardRates.md §1.3): today's grid, entry with a server preview, history. */
export default function BoardRatesPage() {
  const { state, reload } = useBoardRateData();
  const [entering, setEntering] = useState(false);
  const canEnter = usePermissions().has(InventoryPermissions.rateConfigure);
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    const extra = canEnter ? <Button type="primary" icon={<EditOutlined />} onClick={() => setEntering(true)}>Enter rates</Button> : null;
    return (
      <Card>
        <Tabs tabBarExtraContent={extra} items={[
          { key: 'today', label: `Today (${formatAccountingDate(state.data.today.rateDate)})`, children: <TodayRatesGrid rows={state.data.today.rows} /> },
          { key: 'history', label: 'History', children: <RateHistoryTab metals={state.data.metals} /> },
        ]} />
      </Card>
    );
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Board rates" titleExtra={<ScreenHelpButton />} subtitle="The day's gold and silver rates per gram. Sales and purchases take their rate from here, never from a typed price." />
      {body()}
      {entering && state.data && <EnterRatesDrawer metals={state.data.metals} onClose={() => setEntering(false)} onSaved={() => { setEntering(false); void reload(); }} />}
    </div>
  );
}
