import { CheckOutlined, CloseOutlined } from '@ant-design/icons';
import { Button, Card, Space, Tabs, Tooltip } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { DataTable, type DataColumn } from '@/shared/components/data-table';
import { IconAction } from '@/shared/components/IconAction';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { DECIDED_COLUMNS, PENDING_COLUMNS } from '../components/approvals/approvalColumns';
import { ApprovalJournalDrawer } from '../components/approvals/ApprovalJournalDrawer';
import { BulkApprovalResultDialog, BulkApproveDialog } from '../components/approvals/BulkApprovalDialogs';
import { DecisionDialog, type Decision } from '../components/approvals/DecisionDialog';
import { useApprovalList, useApprovalPage } from '../hooks/useApprovalData';
import { useApprovalDecisions } from '../hooks/useApprovalDecisions';
import { AccountsPermissions } from '../models/accountsPermissions';
import { ApprovalLimits, type ApprovalInstance } from '../models/approvalModels';

type Tab = 'pending' | 'decided';

/** Approve / Reject buttons of a pending row (the API checks eligibility again). */
function decisionColumn(onDecide: (instance: ApprovalInstance, decision: Decision) => void): DataColumn<ApprovalInstance> {
  return {
    key: 'actions', title: '', value: () => '', exportable: false, width: 100,
    render: (a) => (
      <Space size={0} onClick={(e) => e.stopPropagation()}>
        <IconAction title="Approve" tone="success" icon={<CheckOutlined />} onClick={() => onDecide(a, 'approve')} />
        <IconAction title="Reject" tone="danger" icon={<CloseOutlined />} onClick={() => onDecide(a, 'reject')} />
      </Space>
    ),
  };
}

function columnsFor(tab: Tab, canDecide: boolean, onDecide: (instance: ApprovalInstance, decision: Decision) => void): readonly DataColumn<ApprovalInstance>[] {
  if (tab === 'decided') return DECIDED_COLUMNS;
  return canDecide ? [...PENDING_COLUMNS, decisionColumn(onDecide)] : PENDING_COLUMNS;
}

/** "Approve selected (n)" in the table toolbar; disabled until at least one row is selected or above the bulk limit. */
function BulkApproveButton({ count, onClick }: { readonly count: number; readonly onClick: () => void }) {
  const tooMany = count > ApprovalLimits.bulkMax;
  return (
    <Tooltip title={tooMany ? `At most ${ApprovalLimits.bulkMax} approvals at once.` : undefined}>
      <Button type="primary" icon={<CheckOutlined />} disabled={count === 0 || tooMany} onClick={onClick}>
        Approve selected{count > 0 ? ` (${count})` : ''}
      </Button>
    </Tooltip>
  );
}

/** Selected pending rows that are still listed (a reload drops rows decided meanwhile). */
function useSelection(items: readonly ApprovalInstance[] | undefined) {
  const [keys, setKeys] = useState<string[]>([]);
  const listed = new Set((items ?? []).map((i) => i.id));
  const selectedKeys = keys.filter((k) => listed.has(k));
  const selected = (items ?? []).filter((i) => selectedKeys.includes(i.id));
  return { selectedKeys, selected, setKeys, clear: () => setKeys([]) };
}

/** One tab: its list, selection with bulk approval (pending), the decision dialogs and the details drawer. */
function ApprovalTab({ tab }: { readonly tab: Tab }) {
  const { list, query, setQuery, reset, items } = useApprovalList(tab);
  const [opened, setOpened] = useState<ApprovalInstance | null>(null);
  const selection = useSelection(items);
  const decisions = useApprovalDecisions(() => { setOpened(null); selection.clear(); void list.reload(); });
  const canDecide = usePermissions().has(AccountsPermissions.approvalDecide) && tab === 'pending';
  const columns = columnsFor(tab, canDecide, (instance, decision) => decisions.setDeciding({ instance, decision }));
  const page = useApprovalPage(items, columns, query);
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <>
      <DataTable<ApprovalInstance> rowKey={(a) => a.id} columns={columns} page={page} loading={list.state.phase === 'loading'} query={query} onQueryChange={setQuery}
        onReset={reset} onRowClick={setOpened} searchPlaceholder="Search journal" scrollX={900} emptyText={tab === 'pending' ? 'Nothing waits for your approval.' : 'You have not decided any approval yet.'}
        {...(canDecide ? { selection: { selectedKeys: selection.selectedKeys, onChange: selection.setKeys }, toolbarExtra: <BulkApproveButton count={selection.selected.length} onClick={() => decisions.setBulk(selection.selected)} /> } : {})} />
      <ApprovalDialogs decisions={decisions} />
      {opened && <ApprovalJournalDrawer instance={opened} onClose={() => setOpened(null)} onDecide={canDecide ? (instance, decision) => decisions.setDeciding({ instance, decision }) : undefined} />}
    </>
  );
}

/** The single decision dialog, the bulk confirmation and the bulk result. */
function ApprovalDialogs({ decisions }: { readonly decisions: ReturnType<typeof useApprovalDecisions> }) {
  const { deciding, bulk, report, busy } = decisions;
  return (
    <>
      {deciding && <DecisionDialog instance={deciding.instance} decision={deciding.decision} busy={busy} onCancel={() => decisions.setDeciding(null)} onConfirm={decisions.decide} />}
      {bulk && <BulkApproveDialog instances={bulk} busy={busy} onCancel={() => decisions.setBulk(null)} onConfirm={decisions.approveBulk} />}
      {report && <BulkApprovalResultDialog report={report} onClose={decisions.closeReport} />}
    </>
  );
}

/** Accounts → My approvals (ApprovalWorkflow.md §1.5): items waiting for the caller and the caller's decisions. */
export default function ApprovalsPage() {
  const [tab, setTab] = useState<Tab>('pending');
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="My approvals" titleExtra={<ScreenHelpButton />} subtitle="Journals waiting for your decision at their current approval level, and the approvals you decided." />
      <Card>
        <Tabs activeKey={tab} onChange={(key) => setTab(key as Tab)} destroyOnHidden
          items={[{ key: 'pending', label: 'Pending', children: <ApprovalTab tab="pending" /> }, { key: 'decided', label: 'Decided', children: <ApprovalTab tab="decided" /> }]} />
      </Card>
    </div>
  );
}
