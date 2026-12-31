import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { REGISTRATION_COLUMNS } from '../components/tax/taxColumns';
import { TaxRegistrationDrawer } from '../components/tax/TaxRegistrationDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { useClientList } from '../hooks/useTaxData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { AccountingContext } from '../models/chartModels';
import type { TaxRegistration } from '../models/taxModels';
import { taxService } from '../services/taxService';

/** Accounts → Tax registrations (TaxConfiguration.md §1.1). */
export default function TaxRegistrationsPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <RegistrationsWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Tax registrations" titleExtra={<ScreenHelpButton />} subtitle="The GSTINs of the company and its branches, with the period each is in force." />
      {body()}
    </div>
  );
}

/** Undefined = closed, null = new registration. */
type Opened = TaxRegistration | null | undefined;

function useRegistrations() {
  const list = useAsyncData(async (signal) => {
    const [registrations, units] = await Promise.all([taxService.registrations(signal), taxService.units(signal)]);
    return { registrations, units };
  }, []);
  const table = useClientList({ rows: list.state.data?.registrations, columns: REGISTRATION_COLUMNS, title: 'Tax registrations', fileName: 'accounts-tax-registrations' });
  return { list, table };
}

function RegistrationsWorkspace({ context }: { readonly context: AccountingContext }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { list, table } = useRegistrations();
  const { has } = usePermissions();
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  const create = has(AccountsPermissions.taxConfigure) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New registration</Button>;
  const saved = () => { setOpened(undefined); void list.reload(); };
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<TaxRegistration> rowKey={(r) => r.id} columns={REGISTRATION_COLUMNS} page={table.page} loading={list.state.phase === 'loading'} query={table.query} onQueryChange={table.setQuery}
              onReset={table.reset} exporter={table.exporter} onRowClick={setOpened} toolbarExtra={create} searchPlaceholder="Search unit or legal name" scrollX={1100} emptyText="No GST registration yet." />}
      </Card>
      {opened !== undefined && <TaxRegistrationDrawer registration={opened} units={list.state.data?.units ?? []} onClose={() => setOpened(undefined)} onSaved={saved} />}
    </>
  );
}
