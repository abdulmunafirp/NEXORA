import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable, applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { BANK_ACCOUNT_COLUMNS } from '../components/banking/bankColumns';
import { BankAccountDrawer } from '../components/banking/BankAccountDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { BankAccount } from '../models/bankModels';
import type { AccountingContext } from '../models/chartModels';
import { bankAccountService } from '../services/bankAccountService';

/** Accounts → Bank and cash accounts (CashAndBank.md §1.4). */
export default function BankAccountsPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <BankAccountsWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Bank and cash accounts" titleExtra={<ScreenHelpButton />} subtitle="Where the company holds money; vouchers receive into and pay from these accounts." />
      {body()}
    </div>
  );
}

/** Undefined = closed, null = new account. */
type Opened = BankAccount | null | undefined;

function useBankAccountsTable() {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => bankAccountService.list(signal), []);
  const { page, matching } = useClientTable(list.state.data, BANK_ACCOUNT_COLUMNS, query);
  const exporter = useTableExport({
    title: 'Bank and cash accounts', fileName: 'accounts-bank-accounts', columns: BANK_ACCOUNT_COLUMNS,
    fetchRows: () => Promise.resolve(applyQueryToExport({ rows: matching, totalCount: matching.length, truncated: false, maxRows: matching.length }, BANK_ACCOUNT_COLUMNS, query)),
    criteria: describeCriteria(query, BANK_ACCOUNT_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: true,
  });
  return { query, setQuery, reset, list, page, exporter };
}

function BankAccountsWorkspace({ context }: { readonly context: AccountingContext }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { query, setQuery, reset, list, page, exporter } = useBankAccountsTable();
  const { has } = usePermissions();
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  const create = context.canHoldAccounts && has(AccountsPermissions.bankConfigure) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New account</Button>;
  const saved = () => { setOpened(undefined); void list.reload(); };
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<BankAccount> rowKey={(a) => a.id} columns={BANK_ACCOUNT_COLUMNS} page={page} loading={list.state.phase === 'loading'} query={query} onQueryChange={setQuery}
              onReset={reset} exporter={exporter} onRowClick={setOpened} toolbarExtra={create} searchPlaceholder="Search name" scrollX={900} emptyText="No bank or cash accounts yet." />}
      </Card>
      {opened !== undefined && <BankAccountDrawer account={opened} canChange={context.canHoldAccounts} onClose={() => setOpened(undefined)} onSaved={saved} />}
    </>
  );
}
