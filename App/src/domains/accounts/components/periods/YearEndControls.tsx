import { LockOutlined, UnlockOutlined } from '@ant-design/icons';
import { Button, Tag, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useYearCloseActions } from '../../hooks/useYearCloseActions';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { YEAR_STATUS_VIEW, latestClosedYearId, type FinancialYear } from '../../models/calendarModels';
import { JournalViewDrawer } from '../journals/JournalViewDrawer';
import { YearCloseDialog } from './YearCloseDialog';
import { YearReopenDialog } from './YearReopenDialog';

interface YearEndControlsProps {
  readonly year: FinancialYear;
  readonly years: readonly FinancialYear[];
  /** False for an inactive company: actions are hidden (the API refuses them anyway). */
  readonly canChange: boolean;
  readonly onChanged: () => void;
}

/** Closing journal (opens it read-only) and time of the close of a Closed year. */
function ClosedFacts({ year, onOpenJournal }: { readonly year: FinancialYear; readonly onOpenJournal: (journalId: string) => void }) {
  const { closingJournalId, closingJournalNumber } = year;
  return (
    <Typography.Text type="secondary">
      Closing journal{' '}
      {closingJournalId
        ? <Typography.Link onClick={() => onOpenJournal(closingJournalId)}>{closingJournalNumber ?? 'View journal'}</Typography.Link>
        : 'none (no income or expense balance)'}
      {year.closedAt && <>, closed{formatDateTime(year.closedAt)}</>}
    </Typography.Text>
  );
}

/** Status tag of the year plus what belongs to the status: the closing facts, the running request or the re-open reason. */
function YearStatusFacts({ year, onOpenJournal }: { readonly year: FinancialYear; readonly onOpenJournal: (journalId: string) => void }) {
  const view = YEAR_STATUS_VIEW[year.status];
  return (
    <>
      <Tag color={view.color}>{view.label}</Tag>
      {year.status === 'Closed' && <ClosedFacts year={year} onOpenJournal={onOpenJournal} />}
      {year.status === 'Closing' && <Typography.Text type="secondary">{year.pendingRequestKind === 'Reopen' ? 'Reversing the closing journal' : 'Posting the closing journal'} - the page refreshes by itself.</Typography.Text>}
      {year.status === 'Open' && year.reopenReason && <Typography.Text type="secondary">Re-opened: {year.reopenReason}</Typography.Text>}
    </>
  );
}

/** Year-end close of the selected year (YearEndClosing.md §1.5): status, Close year (checklist) and Re-open year (reason). */
export function YearEndControls({ year, years, canChange, onChanged }: YearEndControlsProps) {
  const { has } = usePermissions();
  const ops = useYearCloseActions(onChanged);
  const [journalId, setJournalId] = useState<string | null>(null);
  const canClose = canChange && year.status === 'Open' && has(AccountsPermissions.yearClose);
  const canReopen = canChange && has(AccountsPermissions.yearReopen) && latestClosedYearId(years) === year.id;
  return (
    <div className="flex flex-wrap items-center gap-3">
      <YearStatusFacts year={year} onOpenJournal={setJournalId} />
      {canClose && <Button icon={<LockOutlined />} onClick={() => ops.setClosing(year)}>Close year</Button>}
      {canReopen && <Button icon={<UnlockOutlined />} onClick={() => ops.setReopening(year)}>Re-open year</Button>}
      {ops.closing && <YearCloseDialog year={ops.closing} busy={ops.busy} onCancel={() => ops.setClosing(null)} onConfirm={() => ops.close(year)} />}
      {ops.reopening && <YearReopenDialog year={ops.reopening} busy={ops.busy} onCancel={() => ops.setReopening(null)} onConfirm={(reason) => ops.reopen(year, reason)} />}
      {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
    </div>
  );
}
