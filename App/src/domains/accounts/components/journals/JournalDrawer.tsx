import { AttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { CheckCircleOutlined, CopyOutlined, RollbackOutlined, SaveOutlined, SendOutlined, StopOutlined, SwapOutlined } from '@ant-design/icons';
import { App, Button, Drawer, Skeleton, Space } from 'antd';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useJournal } from '../../hooks/useJournalData';
import { useJournalActions } from '../../hooks/useJournalActions';
import { useJournalEditor } from '../../hooks/useJournalEditor';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { JOURNAL_STATUS_VIEW, type Journal, type JournalBranch, type PostableAccount } from '../../models/journalModels';
import type { PartyOption } from '../../models/partyModels';
import { CancelJournalDialog } from './CancelJournalDialog';
import { JournalAuthorship } from './JournalAuthorship';
import { JournalHeaderFields } from './JournalHeaderFields';
import { JournalLineGrid } from './JournalLineGrid';
import { JournalReadOnly } from './JournalReadOnly';
import { JournalTotals } from './JournalTotals';
import { PostJournalDialog, ReverseJournalDialog } from './PostingDialogs';

interface JournalDrawerProps {
  /** The journal to open; null for a new journal. */
  readonly journalId: string | null;
  readonly accounts: readonly PostableAccount[];
  readonly branches: readonly JournalBranch[];
  readonly parties: readonly PartyOption[];
  readonly canChange: boolean;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (journalId: string) => void;
}

/** Loads the journal, then shows the workbench (a new journal starts empty). */
export function JournalDrawer(props: JournalDrawerProps) {
  const size = useDrawerSize(1180);
  const { state, reload } = useJournal(props.journalId);
  if (props.journalId && !state.data) {
    return (
      <Drawer open title="Journal" onClose={props.onClose} size={size} destroyOnHidden>
        {state.phase === 'failed' ? <LoadError error={state.error} onRetry={() => void reload()} /> : <Skeleton active paragraph={{ rows: 10 }} />}
      </Drawer>
    );
  }
  return <JournalWorkbench key={props.journalId ?? 'new'} {...props} initial={state.data ?? null} size={size} />;
}

interface WorkbenchProps extends JournalDrawerProps {
  readonly initial: Journal | null;
  readonly size: number | string;
}

/** Draft entry (header, line grid, totals) or the read-only view; actions by status and permission; unsaved-changes guard. */
function JournalWorkbench({ initial, accounts, branches, parties, canChange, onClose, onChanged, onOpen, size }: WorkbenchProps) {
  const { modal } = App.useApp();
  const { has } = usePermissions();
  const editor = useJournalEditor(initial);
  const ops = useJournalActions(editor, onChanged, onOpen, initial);
  const journal = ops.journal;
  // Vouchers and other typed journals are edited on their own screens (the API refuses them here).
  const editable = canChange && (journal ? journal.status === 'Draft' && journal.journalType === 'General' && has(AccountsPermissions.journalEdit) : has(AccountsPermissions.journalCreate));
  const close = () => (editor.dirty && editable ? modal.confirm({ title: 'Discard unsaved changes?', okText: 'Discard', okButtonProps: { danger: true }, onOk: onClose }) : onClose());
  const title = journal ? `${journal.number ?? journal.draftNumber} · ${JOURNAL_STATUS_VIEW[journal.status].label}` : 'New journal';
  return (
    <Drawer open title={title} onClose={close} size={size} destroyOnHidden extra={<WorkbenchActions journal={journal} editable={editable} canChange={canChange} ops={ops} />}>
      {editable ? (
        <div className="flex flex-col gap-6">
          {journal && <JournalAuthorship journal={journal} />}
          <JournalHeaderFields header={editor.header} branches={branches} onChange={editor.setHeader} />
          <JournalLineGrid editor={editor} accounts={accounts} branches={branches} parties={parties} />
          <JournalTotals {...editor.totals} currencyCode={journal?.currencyCode ?? null} />
          {journal && <AttachmentsPanel journalId={journal.id} status={journal.status} journalType={journal.journalType} />}
        </div>
      ) : journal && <JournalReadOnly journal={journal} onOpen={onOpen} />}
      {ops.cancelling && journal && <CancelJournalDialog journal={journal} busy={ops.busy} onCancel={() => ops.setCancelling(false)} onConfirm={ops.cancel} />}
      {ops.dialog === 'post' && journal && <PostJournalDialog journal={journal} busy={ops.busy} onCancel={() => ops.setDialog(null)} onConfirm={ops.post} />}
      {ops.dialog === 'reverse' && journal && <ReverseJournalDialog journal={journal} busy={ops.busy} onCancel={() => ops.setDialog(null)} onConfirm={ops.reverse} />}
    </Drawer>
  );
}

interface WorkbenchActionsProps {
  readonly journal: Journal | null;
  readonly editable: boolean;
  readonly canChange: boolean;
  readonly ops: ReturnType<typeof useJournalActions>;
}

function WorkbenchActions({ journal, editable, canChange, ops }: WorkbenchActionsProps) {
  const { has } = usePermissions();
  const { session } = useAuth();
  const cancellable = canChange && journal && (journal.status === 'Draft' || journal.status === 'Approved') && has(AccountsPermissions.journalCancel);
  const waiting = journal?.status === 'Submitted' || journal?.status === 'UnderApproval';
  const withdrawable = canChange && waiting && journal?.submittedByUserId === session?.claims.userId && has(AccountsPermissions.journalSubmit);
  return (
    <Space wrap>
      {journal && canChange && has(AccountsPermissions.journalCreate) && <Button icon={<CopyOutlined />} onClick={ops.copy} disabled={ops.busy}>Copy</Button>}
      {withdrawable && <Button icon={<RollbackOutlined />} onClick={ops.withdraw} disabled={ops.busy}>Withdraw</Button>}
      {canChange && journal?.status === 'Approved' && has(AccountsPermissions.journalPost) && <Button type="primary" icon={<CheckCircleOutlined />} onClick={() => ops.setDialog('post')} disabled={ops.busy}>Post</Button>}
      {canChange && journal?.status === 'Posted' && journal.journalType !== 'Reversal' && has(AccountsPermissions.journalReverse) && <Button danger icon={<SwapOutlined />} onClick={() => ops.setDialog('reverse')} disabled={ops.busy}>Reverse</Button>}
      {cancellable && <Button danger icon={<StopOutlined />} onClick={() => ops.setCancelling(true)} disabled={ops.busy}>Cancel</Button>}
      {editable && <Button icon={<SaveOutlined />} onClick={ops.save} loading={ops.busy}>Save draft</Button>}
      {editable && has(AccountsPermissions.journalSubmit) && <Button type="primary" icon={<SendOutlined />} onClick={ops.submit} loading={ops.busy}>Submit</Button>}
    </Space>
  );
}
