import { RedoOutlined } from '@ant-design/icons';
import { App, Button, Card, Segmented, Skeleton, Table, Tabs, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { EXCEPTION_COLUMNS, FINDING_COLUMNS } from '../components/postingExceptions/exceptionColumns';
import { ExceptionDrawer } from '../components/postingExceptions/ExceptionDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import { AccountsPermissions } from '../models/accountsPermissions';
import { ExceptionLimits, type PostingException, type ReconciliationFinding } from '../models/postingExceptionModels';
import { postingExceptionService } from '../services/postingExceptionService';

/** Accounts → Posting exceptions (AccountingEventMapping.md §1.8). */
export default function PostingExceptionsPage() {
  const { state, reload } = useAccountingContext();
  const { has } = usePermissions();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    if (!state.data.isFinancialEntity) return <AccountingContextNotice context={state.data} />;
    const canChange = state.data.canHoldAccounts;
    return (
      <Card>
        <Tabs items={[
          { key: 'exceptions', label: 'Exceptions', children: <ExceptionsTab canChange={canChange} /> },
          ...(has(AccountsPermissions.postingReconciliationView) ? [{ key: 'reconciliation', label: 'Reconciliation', children: <ReconciliationTab /> }] : []),
        ]} />
      </Card>
    );
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Posting exceptions" titleExtra={<ScreenHelpButton />} subtitle="Accounting events from other modules that could not be posted automatically." />
      {body()}
    </div>
  );
}

function ExceptionsTab({ canChange }: { readonly canChange: boolean }) {
  const { modal } = App.useApp();
  const { has } = usePermissions();
  const [status, setStatus] = useState<string>('Open');
  const [selected, setSelected] = useState<string[]>([]);
  const [opened, setOpened] = useState<PostingException | null>(null);
  const list = useAsyncData((signal) => postingExceptionService.search(status === 'All' ? null : status, signal), [status]);
  const { run, busy } = useAction();
  const reprocess = () => void run(() => postingExceptionService.reprocess(selected)).then((outcomes) => {
    if (!outcomes) return;
    const posted = outcomes.filter((o) => o.posted).length;
    modal.info({ title: 'Reprocess finished', content: `${posted} of ${outcomes.length} posted; ${outcomes.length - posted} still open.` });
    setSelected([]);
    void list.reload();
  });
  const canReprocess = canChange && has(AccountsPermissions.postingExceptionReprocess) && status === 'Open';
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <Segmented value={status} onChange={(v) => { setStatus(String(v)); setSelected([]); }} options={['Open', 'Reprocessed', 'Discarded', 'All']} />
        {canReprocess && <Button icon={<RedoOutlined />} disabled={selected.length === 0 || selected.length > ExceptionLimits.bulkMax} loading={busy} onClick={reprocess}>Reprocess selected ({selected.length})</Button>}
      </div>
      <Table<PostingException> rowKey="id" size="small" loading={list.state.phase === 'loading'} columns={EXCEPTION_COLUMNS} dataSource={[...(list.state.data?.items ?? [])]} scroll={{ x: 900 }}
        {...(canReprocess ? { rowSelection: { selectedRowKeys: selected, onChange: (keys: React.Key[]) => setSelected(keys.map(String)) } } : {})} pagination={{ pageSize: 20, hideOnSinglePage: true }}
        onRow={(e) => ({ onClick: () => setOpened(e), className: 'cursor-pointer' })} locale={{ emptyText: 'No posting exceptions.' }} />
      {opened && <ExceptionDrawer exception={opened} canChange={canChange} onClose={() => setOpened(null)} onChanged={() => { setOpened(null); void list.reload(); }} />}
    </div>
  );
}

function ReconciliationTab() {
  const { state, reload } = useAsyncData((signal) => postingExceptionService.reconciliation(signal), []);
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <div className="flex flex-col gap-3">
      <Typography.Text type="secondary">The last 30 days: events posted without a journal, automatic journals without an event, several journals for one document and exceptions open for more than a day.</Typography.Text>
      <Table<ReconciliationFinding> rowKey={(f) => `${f.kind}-${f.sourceEventId ?? ''}-${f.sourceDocumentId ?? ''}-${f.journalId ?? ''}`} size="small" pagination={false} loading={state.phase === 'loading'}
        columns={FINDING_COLUMNS} dataSource={[...(state.data ?? [])]} locale={{ emptyText: 'No differences – events, journals and exceptions agree.' }} scroll={{ x: 700 }} />
    </div>
  );
}
