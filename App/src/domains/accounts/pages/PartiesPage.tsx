import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { PARTY_COLUMNS } from '../components/parties/partyColumns';
import { PartyDrawer } from '../components/parties/PartyDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { usePartiesTable } from '../hooks/usePartyData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { AccountingContext } from '../models/chartModels';
import type { PartyListItem } from '../models/partyModels';

/** Accounts → Customers and suppliers (ReceivablesPayables.md §1.6). */
export default function PartiesPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <PartiesWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Customers and suppliers" titleExtra={<ScreenHelpButton />} subtitle="Parties of the active company, their open items and ledger." />
      {body()}
    </div>
  );
}

/** Undefined = drawer closed, null = new party, string = that party. */
type Opened = string | null | undefined;

function PartiesWorkspace({ context }: { readonly context: AccountingContext }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { query, setQuery, reset, list, exporter } = usePartiesTable();
  const { has } = usePermissions();
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  const create = context.canHoldAccounts && has(AccountsPermissions.partyCreate) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New party</Button>;
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<PartyListItem> rowKey={(p) => p.id} columns={PARTY_COLUMNS} page={list.state.data} loading={list.state.phase === 'loading'} query={query}
              onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={(p) => setOpened(p.id)} toolbarExtra={create}
              searchPlaceholder="Search code, name or category" scrollX={900} emptyText="No customers or suppliers yet." />}
      </Card>
      {opened !== undefined && <PartyDrawer partyId={opened} canChange={context.canHoldAccounts} onClose={() => setOpened(undefined)} onChanged={() => void list.reload()} />}
    </>
  );
}
