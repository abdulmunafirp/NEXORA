import { AttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { CheckCircleOutlined, CopyOutlined, PrinterOutlined, RollbackOutlined, SaveOutlined, SendOutlined, StopOutlined, SwapOutlined } from '@ant-design/icons';
import { App, Button, Card, Descriptions, Drawer, Popconfirm, Skeleton, Space } from 'antd';
import { useMemo } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { VoucherFormData } from '../../hooks/useVoucherData';
import { useVoucher } from '../../hooks/useVoucherData';
import { useVoucherActions } from '../../hooks/useVoucherActions';
import { useVoucherEditor } from '../../hooks/useVoucherEditor';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { formatAmount } from '../../models/amountFormat';
import { JOURNAL_STATUS_VIEW } from '../../models/journalModels';
import { VOUCHER_TYPE_LABEL, type Voucher, type VoucherType } from '../../models/voucherModels';
import { lineAccountsFor } from '../../models/voucherPartyLine';
import { voucherService } from '../../services/voucherService';
import { CancelJournalDialog } from '../journals/CancelJournalDialog';
import { JournalAuthorship } from '../journals/JournalAuthorship';
import { JournalHeaderFields } from '../journals/JournalHeaderFields';
import { JournalLineGrid } from '../journals/JournalLineGrid';
import { JournalReadOnly } from '../journals/JournalReadOnly';
import { JournalTotals } from '../journals/JournalTotals';
import { VoucherAllocationPanel } from './VoucherAllocationPanel';
import { VoucherHeaderFields } from './VoucherHeaderFields';

interface VoucherDrawerProps {
  readonly type: VoucherType;
  /** The voucher to open; null for a new one. */
  readonly voucherId: string | null;
  readonly form: VoucherFormData;
  readonly canChange: boolean;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (voucherId: string) => void;
}

/** Loads the voucher, then shows the entry form (a new voucher starts empty). */
export function VoucherDrawer(props: VoucherDrawerProps) {
  const size = useDrawerSize(1180);
  const { state, reload } = useVoucher(props.voucherId);
  if (props.voucherId && !state.data) {
    return (
      <Drawer open title={`${VOUCHER_TYPE_LABEL[props.type]} voucher`} onClose={props.onClose} size={size} destroyOnHidden>
        {state.phase === 'failed' ? <LoadError error={state.error} onRetry={() => void reload()} /> : <Skeleton active paragraph={{ rows: 10 }} />}
      </Drawer>
    );
  }
  return <VoucherWorkbench key={props.voucherId ?? 'new'} {...props} initial={state.data ?? null} size={size} />;
}

/** Statuses in which proposed allocations are shown read-only (they are applied at posting). */
const PENDING_STATUSES: ReadonlySet<string> = new Set(['Submitted', 'UnderApproval', 'Approved']);

const COUNTER_LABEL: Readonly<Record<VoucherType, string>> = { Receipt: 'Received from', Payment: 'Paid to', Contra: 'To' };

/** Bank / cash account, counter party and instrument of a voucher that is no longer a draft. */
function VoucherFacts({ voucher }: { readonly voucher: Voucher }) {
  const counter = voucher.voucherType === 'Contra' ? voucher.counterBankAccountName : voucher.partyName ?? voucher.payee;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} className="mb-4" items={[
      { label: voucher.voucherType === 'Receipt' ? 'Received into' : 'From', children: voucher.bankAccountName ?? '—' },
      { label: COUNTER_LABEL[voucher.voucherType], children: counter ?? '—' },
      { label: 'Amount', children: `${formatAmount(voucher.amount)} ${voucher.journal.currencyCode}` },
      { label: 'Instrument', children: voucher.instrumentNo ?? '—' },
    ]} />
  );
}

interface WorkbenchProps extends VoucherDrawerProps {
  readonly initial: Voucher | null;
  readonly size: number | string;
}

/** Draft entry (header, lines with the generated bank line added by the server) or the read-only view; actions by status and permission. */
function VoucherWorkbench({ type, initial, form, canChange, onClose, onChanged, onOpen, size }: WorkbenchProps) {
  const { modal } = App.useApp();
  const { has } = usePermissions();
  const editor = useVoucherEditor(type, initial);
  const ops = useVoucherActions(editor, initial, onChanged, onOpen);
  const voucher = ops.voucher;
  const editable = canChange && (voucher ? voucher.journal.status === 'Draft' && has(AccountsPermissions.voucherEdit) : has(AccountsPermissions.voucherCreate));
  const close = () => (editor.dirty && editable ? modal.confirm({ title: 'Discard unsaved changes?', okText: 'Discard', okButtonProps: { danger: true }, onOk: onClose }) : onClose());
  const title = voucher ? `${VOUCHER_TYPE_LABEL[type]} ${voucher.journal.number ?? voucher.journal.draftNumber} · ${JOURNAL_STATUS_VIEW[voucher.journal.status].label}` : `New ${type.toLowerCase()} voucher`;
  return (
    <Drawer open title={title} onClose={close} size={size} destroyOnHidden extra={<VoucherActions voucher={voucher} editable={editable} canChange={canChange} ops={ops} />}>
      {editable ? (
        <>
          <VoucherEntry type={type} editor={editor} form={form} voucher={voucher} />
          {voucher && <div className="mt-6"><AttachmentsPanel journalId={voucher.journal.id} status={voucher.journal.status} journalType={voucher.journal.journalType} /></div>}
        </>
      ) : voucher && (
        <>
          <VoucherFacts voucher={voucher} />
          <JournalReadOnly journal={voucher.journal} />
          {voucher.allocations.length > 0 && PENDING_STATUSES.has(voucher.journal.status) && <div className="mt-4"><AllocationSection type={type} editor={editor} editable={false} /></div>}
        </>
      )}
      {ops.cancelling && voucher && <CancelJournalDialog journal={voucher.journal} busy={ops.busy} onCancel={() => ops.setCancelling(false)} onConfirm={ops.cancel} />}
    </Drawer>
  );
}

function VoucherEntry({ type, editor, form, voucher }: { readonly type: VoucherType; readonly editor: ReturnType<typeof useVoucherEditor>; readonly form: VoucherFormData; readonly voucher: Voucher | null }) {
  const side = type === 'Receipt' ? 'credit' : 'debit';
  const userTotal = type === 'Receipt' ? editor.lines.totals.credit : editor.lines.totals.debit;
  const lineAccounts = useMemo(() => form.accounts.filter((a) => a.controlKind !== 'Cash' && a.controlKind !== 'Bank'), [form.accounts]);
  const party = form.parties.find((p) => p.id === editor.header.partyId) ?? null;
  const usedIds = editor.lines.lines.map((l) => l.ledgerAccountId);
  // Receivable / payable accounts limited to the chosen party's own accounts; other accounts stay for split lines.
  const gridAccounts = lineAccountsFor(type, party, lineAccounts, usedIds);
  return (
    <div className="flex flex-col gap-6">
      {voucher && <JournalAuthorship journal={voucher.journal} />}
      <JournalHeaderFields header={editor.lines.header} branches={form.branches} onChange={editor.lines.setHeader} loadPeriod={voucherService.formPeriod} />
      <VoucherHeaderFields type={type} editor={editor} bankAccounts={form.bankAccounts} parties={form.parties} accounts={lineAccounts} />
      {type !== 'Contra' && <JournalLineGrid editor={editor.lines} accounts={gridAccounts} branches={form.branches} parties={form.parties} side={side} />}
      {type !== 'Contra' && <JournalTotals debit={userTotal} credit={userTotal} difference={0} count={editor.lines.totals.count + 1} currencyCode={voucher?.journal.currencyCode ?? null} />}
      {type !== 'Contra' && editor.header.partyId && <AllocationSection type={type} editor={editor} editable />}
    </div>
  );
}

/** The voucher's amount on the header party's lines (credits of a receipt, debits of a payment). */
function partyAmountOf(type: VoucherType, editor: ReturnType<typeof useVoucherEditor>): number {
  return editor.lines.lines.filter((l) => l.partyId === editor.header.partyId).reduce((sum, l) => sum + (type === 'Receipt' ? l.credit ?? 0 : l.debit ?? 0), 0);
}

function AllocationSection({ type, editor, editable }: { readonly type: VoucherType; readonly editor: ReturnType<typeof useVoucherEditor>; readonly editable: boolean }) {
  const { has } = usePermissions();
  if (!editor.header.partyId || !has(AccountsPermissions.allocationManage)) return null;
  return (
    <Card size="small" title={type === 'Receipt' ? 'Settle customer invoices' : 'Settle supplier bills'}>
      <VoucherAllocationPanel type={type} partyId={editor.header.partyId} partyAmount={partyAmountOf(type, editor)} allocations={editor.allocations} editable={editable} onChange={editor.setAllocations} />
    </Card>
  );
}

interface VoucherActionsProps {
  readonly voucher: Voucher | null;
  readonly editable: boolean;
  readonly canChange: boolean;
  readonly ops: ReturnType<typeof useVoucherActions>;
}

function VoucherActions({ voucher, editable, canChange, ops }: VoucherActionsProps) {
  const { has } = usePermissions();
  const { session } = useAuth();
  const status = voucher?.journal.status;
  const waiting = status === 'Submitted' || status === 'UnderApproval';
  const withdrawable = canChange && waiting && voucher?.journal.submittedByUserId === session?.claims.userId && has(AccountsPermissions.voucherSubmit);
  return (
    <Space wrap>
      {voucher && has(AccountsPermissions.voucherPrint) && <Button icon={<PrinterOutlined />} onClick={ops.print} disabled={ops.busy}>Print</Button>}
      {voucher && canChange && has(AccountsPermissions.voucherCreate) && <Button icon={<CopyOutlined />} onClick={ops.copy} disabled={ops.busy}>Copy</Button>}
      {withdrawable && <Button icon={<RollbackOutlined />} onClick={ops.withdraw} disabled={ops.busy}>Withdraw</Button>}
      {canChange && status === 'Approved' && has(AccountsPermissions.voucherPost) && <Popconfirm title="Post this voucher to the general ledger? It gets its number and cannot be changed afterwards." onConfirm={ops.post}><Button type="primary" icon={<CheckCircleOutlined />} disabled={ops.busy}>Post</Button></Popconfirm>}
      {canChange && status === 'Posted' && has(AccountsPermissions.voucherReverse) && <Popconfirm title="Reverse this voucher? A reversal journal with swapped amounts is posted (date per the company setting)." onConfirm={ops.reverse}><Button danger icon={<SwapOutlined />} disabled={ops.busy}>Reverse</Button></Popconfirm>}
      {canChange && (status === 'Draft' || status === 'Approved') && has(AccountsPermissions.voucherCancel) && <Button danger icon={<StopOutlined />} onClick={() => ops.setCancelling(true)} disabled={ops.busy}>Cancel</Button>}
      {editable && <Button icon={<SaveOutlined />} onClick={ops.save} loading={ops.busy}>Save draft</Button>}
      {editable && has(AccountsPermissions.voucherSubmit) && <Button type="primary" icon={<SendOutlined />} onClick={ops.submit} loading={ops.busy}>Submit</Button>}
    </Space>
  );
}
