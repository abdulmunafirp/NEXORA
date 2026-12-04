import { CheckCircleOutlined, SaveOutlined, SendOutlined, SwapOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Descriptions, Popconfirm, Skeleton, Space, Tag, Typography } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { JournalLineGrid } from '../components/journals/JournalLineGrid';
import { JournalReadOnly } from '../components/journals/JournalReadOnly';
import { JournalTotals } from '../components/journals/JournalTotals';
import { useAccountingContext } from '../hooks/useChartData';
import { useJournalEditor, type JournalEditor } from '../hooks/useJournalEditor';
import { useOpeningActions } from '../hooks/useOpeningActions';
import { useOpeningBalances, type OpeningData } from '../hooks/useOpeningData';
import { AccountsPermissions } from '../models/accountsPermissions';
import { formatAmount } from '../models/amountFormat';
import { JOURNAL_STATUS_VIEW } from '../models/journalModels';
import type { OpeningBalances } from '../models/openingModels';

/** Accounts → Opening balances (OpeningBalances.md §1.4). */
export default function OpeningBalancesPage() {
  const context = useAccountingContext();
  const data = useOpeningBalances();
  const body = () => {
    const failed = [context.state, data.state].find((s) => s.phase === 'failed');
    if (failed && 'error' in failed) return <LoadError error={failed.error} onRetry={() => { void context.reload(); void data.reload(); }} />;
    if (!context.state.data || !data.state.data) return <Skeleton active paragraph={{ rows: 10 }} />;
    if (!context.state.data.isFinancialEntity) return <AccountingContextNotice context={context.state.data} />;
    const opening = data.state.data.opening;
    return <OpeningWorkspace key={`${opening.journal?.id ?? 'new'}-${opening.journal?.rowVersion ?? 0}`} data={data.state.data} canChange={context.state.data.canHoldAccounts} onChanged={() => void data.reload()} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Opening balances" titleExtra={<ScreenHelpButton />} subtitle="The balances the company starts with: one opening journal on the first day of the first financial year." />
      {body()}
    </div>
  );
}

function OpeningFacts({ opening }: { readonly opening: OpeningBalances }) {
  const status = opening.journal?.status;
  const diff = opening.differenceAccount;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2, xl: 4 }} items={[
      { label: 'Date', children: opening.date ? `${formatAccountingDate(opening.date)} (${opening.yearCode ?? ''})` : '—' },
      { label: 'Status', children: status ? <Tag color={JOURNAL_STATUS_VIEW[status].color}>{JOURNAL_STATUS_VIEW[status].label}</Tag> : <Tag>Not started</Tag> },
      { label: 'Number', children: opening.journal?.number ?? opening.journal?.draftNumber ?? '—' },
      { label: 'Difference account', children: diff ? <span className={diff.balance !== 0 ? 'text-red-600' : ''}>{`${diff.code} ${diff.name} · ${formatAmount(diff.balance)}`}</span> : 'None flagged' },
    ]} />
  );
}

/** Where a remaining difference goes when the journal is finalised. */
function DifferenceHint({ difference, opening }: { readonly difference: number; readonly opening: OpeningBalances }) {
  if (difference === 0) return null;
  const target = opening.differenceAccount;
  return target
    ? <Alert type="warning" showIcon message={`The lines differ by ${formatAmount(Math.abs(difference))}; finalising posts the difference to ${target.code} ${target.name}.`} />
    : <Alert type="error" showIcon message="The lines do not balance and no account is flagged as Opening balance difference: flag an Equity account in the Chart of accounts, or balance the lines." />;
}

function OpeningWorkspace({ data, canChange, onChanged }: { readonly data: OpeningData; readonly canChange: boolean; readonly onChanged: () => void }) {
  const { has } = usePermissions();
  const opening = data.opening;
  const editor = useJournalEditor(opening.journal);
  const ops = useOpeningActions(opening, editor, onChanged);
  const editable = canChange && has(AccountsPermissions.openingEdit) && (!opening.journal || opening.journal.status === 'Draft');
  if (!opening.date) return <Alert type="info" showIcon message="Create the company's first financial year (Years and periods) before entering opening balances." />;
  return (
    <Card title="Opening journal" extra={<OpeningActions opening={opening} editable={editable} canChange={canChange} ops={ops} />}>
      <div className="flex flex-col gap-4">
        <OpeningFacts opening={opening} />
        {editable ? <OpeningEntry data={data} editor={editor} /> : opening.journal && <JournalReadOnly journal={opening.journal} />}
      </div>
    </Card>
  );
}

function OpeningEntry({ data, editor }: { readonly data: OpeningData; readonly editor: JournalEditor }) {
  return (
    <>
      <Typography.Text type="secondary">Enter balance-sheet accounts only. For receivable and payable accounts add one line per open invoice or advance with the customer or supplier; they become open items.</Typography.Text>
      <JournalLineGrid editor={editor} accounts={data.accounts} branches={data.branches} parties={data.parties} />
      <JournalTotals debit={editor.totals.debit} credit={editor.totals.credit} difference={editor.totals.difference} count={editor.totals.count} currencyCode={data.opening.journal?.currencyCode ?? null} />
      <DifferenceHint difference={editor.totals.difference} opening={data.opening} />
    </>
  );
}

interface OpeningActionsProps {
  readonly opening: OpeningBalances;
  readonly editable: boolean;
  readonly canChange: boolean;
  readonly ops: ReturnType<typeof useOpeningActions>;
}

function OpeningActions({ opening, editable, canChange, ops }: OpeningActionsProps) {
  const { has } = usePermissions();
  const status = opening.journal?.status;
  return (
    <Space wrap>
      {editable && <Button icon={<SaveOutlined />} onClick={ops.save} loading={ops.busy}>Save draft</Button>}
      {editable && has(AccountsPermissions.openingFinalise) && (
        <Popconfirm title="Finalise and submit? A remaining difference goes to the flagged account; the journal then waits for approval." onConfirm={() => void ops.finalise()}>
          <Button type="primary" icon={<SendOutlined />} disabled={ops.busy}>Finalise and submit</Button>
        </Popconfirm>
      )}
      {canChange && status === 'Approved' && has(AccountsPermissions.journalPost) && (
        <Popconfirm title="Post the opening balances? They get the next OB number." onConfirm={ops.post}><Button type="primary" icon={<CheckCircleOutlined />} disabled={ops.busy}>Post</Button></Popconfirm>
      )}
      {canChange && status === 'Posted' && has(AccountsPermissions.journalReverse) && (
        <Popconfirm title="Reverse the opening journal? A reversal is posted and new opening balances can be entered." onConfirm={ops.reverse}><Button danger icon={<SwapOutlined />} disabled={ops.busy}>Reverse</Button></Popconfirm>
      )}
    </Space>
  );
}
