import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton, Tabs } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { VoucherDrawer } from '../components/vouchers/VoucherDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { useVoucherFormData, useVouchersTable, type VoucherFormData } from '../hooks/useVoucherData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { AccountingContext } from '../models/chartModels';
import { VOUCHER_TYPES, type VoucherListItem, type VoucherType } from '../models/voucherModels';
import { JournalsWorkspace } from './JournalsPage';

/** Accounts → Vouchers (VoucherManagement.md §1.5): receipts, payments, contra vouchers and journals. */
export default function VouchersPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <VouchersWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Vouchers" titleExtra={<ScreenHelpButton />} subtitle="Receipts, payments and transfers between bank and cash accounts of the active company." />
      {body()}
    </div>
  );
}

const TAB_LABEL: Readonly<Record<VoucherType, string>> = { Receipt: 'Receipts', Payment: 'Payments', Contra: 'Contra' };

function VouchersWorkspace({ context }: { readonly context: AccountingContext }) {
  const form = useVoucherFormData(context.isFinancialEntity);
  const { has } = usePermissions();
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  if (form.state.phase === 'failed' && !form.state.data) return <LoadError error={form.state.error} onRetry={() => void form.reload()} />;
  if (!form.state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
  const data = form.state.data;
  const tabs = VOUCHER_TYPES.map((type) => ({ key: type, label: TAB_LABEL[type], children: <VoucherTab type={type} context={context} form={data} /> }));
  const journals = has(AccountsPermissions.journalView) ? [{ key: 'journals', label: 'Journals', children: <JournalsWorkspace context={context} /> }] : [];
  return (
    <>
      <AccountingContextNotice context={context} />
      <Tabs items={[...tabs, ...journals]} destroyOnHidden />
    </>
  );
}

/** Undefined = drawer closed, null = new voucher, string = that voucher. */
type Opened = string | null | undefined;

function VoucherTab({ type, context, form }: { readonly type: VoucherType; readonly context: AccountingContext; readonly form: VoucherFormData }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { query, setQuery, reset, list, exporter, columns } = useVouchersTable(type);
  const { has } = usePermissions();
  const create = context.canHoldAccounts && has(AccountsPermissions.voucherCreate) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New {type.toLowerCase()}</Button>;
  return (
    <>
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<VoucherListItem> rowKey={(v) => v.id} columns={columns} page={list.state.data} loading={list.state.phase === 'loading'} query={query}
              onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={(v) => setOpened(v.id)} toolbarExtra={create}
              searchPlaceholder="Search number or narration" scrollX={1000} emptyText={`No ${type.toLowerCase()} vouchers yet.`} />}
      </Card>
      {form.bankAccounts.length === 0 && <Card className="mt-4">No active bank or cash account yet – create one in Bank and cash accounts before entering vouchers.</Card>}
      {opened !== undefined && (
        <VoucherDrawer type={type} voucherId={opened} form={form} canChange={context.canHoldAccounts} onClose={() => setOpened(undefined)}
          onChanged={() => void list.reload()} onOpen={setOpened} />
      )}
    </>
  );
}
