import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { JOURNAL_COLUMNS } from '../components/journals/journalColumns';
import { JournalDrawer } from '../components/journals/JournalDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { useJournalFormData, useJournalsTable } from '../hooks/useJournalData';
import { AccountsPermissions } from '../models/accountsPermissions';
import type { AccountingContext } from '../models/chartModels';
import type { JournalListItem } from '../models/journalModels';

/** Accounts → Journals (JournalManagement.md §1.6). */
export default function JournalsPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <JournalsWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Journals" titleExtra={<ScreenHelpButton />} subtitle="Manual journals of the active company: drafts, submission and their status." />
      {body()}
    </div>
  );
}

/** Undefined = drawer closed, null = new journal, string = that journal. */
type Opened = string | null | undefined;

/** The journal list and drawer (also the Journals tab of the Vouchers screen). */
export function JournalsWorkspace({ context }: { readonly context: AccountingContext }) {
  const [opened, setOpened] = useState<Opened>(undefined);
  const { query, setQuery, reset, list, exporter } = useJournalsTable();
  const form = useJournalFormData(context.isFinancialEntity);
  const { has } = usePermissions();
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  const newJournal = context.canHoldAccounts && has(AccountsPermissions.journalCreate) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened(null)}>New journal</Button>;
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <DataTable<JournalListItem> rowKey={(j) => j.id} columns={JOURNAL_COLUMNS} page={list.state.data} loading={list.state.phase === 'loading'} query={query}
              onQueryChange={setQuery} onReset={reset} exporter={exporter} onRowClick={(j) => setOpened(j.id)} toolbarExtra={newJournal}
              searchPlaceholder="Search number or narration" scrollX={900} emptyText="No journals yet." />}
      </Card>
      {form.state.phase === 'failed' && <LoadError error={form.state.error} onRetry={() => void form.reload()} />}
      {opened !== undefined && (
        <JournalDrawer journalId={opened} accounts={form.state.data?.accounts ?? []} branches={form.state.data?.branches ?? []} parties={form.state.data?.parties ?? []} canChange={context.canHoldAccounts}
          onClose={() => setOpened(undefined)} onChanged={() => void list.reload()} onOpen={setOpened} />
      )}
    </>
  );
}
