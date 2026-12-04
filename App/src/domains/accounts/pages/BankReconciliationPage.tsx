import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, DatePicker, Empty, Form, InputNumber, Modal, Select, Skeleton, Table } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { RECONCILIATION_LIST_COLUMNS } from '../components/reconciliation/reconciliationColumns';
import { ReconciliationDrawer } from '../components/reconciliation/ReconciliationDrawer';
import { useAccountingContext } from '../hooks/useChartData';
import type { AccountingContext } from '../models/chartModels';
import type { ReconciliationSummary } from '../models/reconciliationModels';
import { reconciliationService } from '../services/reconciliationService';

/** Accounts → Bank reconciliation (CashAndBank.md §1.3–§1.4). */
export default function BankReconciliationPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    if (!state.data.isFinancialEntity) return <AccountingContextNotice context={state.data} />;
    return <ReconciliationWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Bank reconciliation" titleExtra={<ScreenHelpButton />} subtitle="Tick the book entries that appear on the bank statement until the books and the statement agree." />
      {body()}
    </div>
  );
}

function ReconciliationWorkspace({ context }: { readonly context: AccountingContext }) {
  const accounts = useAsyncData((signal) => reconciliationService.bankAccounts(signal), []);
  const [bankAccountId, setBankAccountId] = useState<string | null>(null);
  if (accounts.state.phase === 'failed' && !accounts.state.data) return <LoadError error={accounts.state.error} onRetry={() => void accounts.reload()} />;
  const options = (accounts.state.data ?? []).map((a) => ({ value: a.id, label: `${a.name}${a.active ? '' : ' (inactive)'} · ${a.kind}` }));
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card>
        <div className="flex flex-col gap-4">
          <Select className="w-full max-w-md" showSearch optionFilterProp="label" placeholder="Choose a bank or cash account" loading={accounts.state.phase === 'loading'}
            options={options} value={bankAccountId} onChange={setBankAccountId} notFoundContent="No bank or cash accounts" aria-label="Bank account" />
          {bankAccountId ? <AccountReconciliations key={bankAccountId} bankAccountId={bankAccountId} canChange={context.canHoldAccounts} /> : <Empty description="Choose an account to see its reconciliations." />}
        </div>
      </Card>
    </>
  );
}

function AccountReconciliations({ bankAccountId, canChange }: { readonly bankAccountId: string; readonly canChange: boolean }) {
  const list = useAsyncData((signal) => reconciliationService.list(bankAccountId, signal), [bankAccountId]);
  const [openedId, setOpenedId] = useState<string | null>(null);
  const [starting, setStarting] = useState(false);
  const hasDraft = (list.state.data ?? []).some((r) => r.status === 'Draft');
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <div className="flex flex-col gap-3">
      {canChange && <Button type="primary" icon={<PlusOutlined />} className="self-start" disabled={hasDraft} title={hasDraft ? 'Complete or cancel the draft first.' : undefined} onClick={() => setStarting(true)}>New reconciliation</Button>}
      <Table<ReconciliationSummary> rowKey="id" size="small" columns={RECONCILIATION_LIST_COLUMNS} dataSource={[...(list.state.data ?? [])]} loading={list.state.phase === 'loading'}
        pagination={{ pageSize: 12, hideOnSinglePage: true }} onRow={(r) => ({ onClick: () => setOpenedId(r.id), className: 'cursor-pointer' })} locale={{ emptyText: 'No reconciliations yet.' }} scroll={{ x: 640 }} />
      {starting && <StartDialog bankAccountId={bankAccountId} onCancel={() => setStarting(false)} onStarted={(id) => { setStarting(false); setOpenedId(id); void list.reload(); }} />}
      {openedId && <ReconciliationDrawer reconciliationId={openedId} canChange={canChange} onClose={() => setOpenedId(null)} onChanged={() => void list.reload()} />}
    </div>
  );
}

interface StartValues {
  readonly statementDate: Dayjs;
  readonly statementBalance: number;
}

/** Statement date (after the last completed reconciliation) and closing balance of the new draft. */
function StartDialog({ bankAccountId, onCancel, onStarted }: { readonly bankAccountId: string; readonly onCancel: () => void; readonly onStarted: (id: string) => void }) {
  const [form] = Form.useForm<StartValues>();
  const { run, busy } = useAction();
  const start = (v: StartValues) => void run(() => reconciliationService.start(bankAccountId, v.statementDate.format('YYYY-MM-DD'), v.statementBalance),
    { success: 'Reconciliation started.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onStarted(r.reconciliation.id));
  return (
    <Modal open title="New reconciliation" okText="Start" onCancel={onCancel} onOk={() => form.submit()} okButtonProps={{ loading: busy }}>
      <Form form={form} layout="vertical" onFinish={start} initialValues={{ statementDate: dayjs(), statementBalance: 0 }}>
        <Form.Item name="statementDate" label="Statement date" rules={[{ required: true }]}><DatePicker format={datePattern()} allowClear={false} className="w-full" /></Form.Item>
        <Form.Item name="statementBalance" label="Statement closing balance" rules={[{ required: true }]}><InputNumber className="w-full" /></Form.Item>
      </Form>
    </Modal>
  );
}
