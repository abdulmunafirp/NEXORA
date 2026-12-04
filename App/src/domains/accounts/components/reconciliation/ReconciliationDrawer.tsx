import { CheckCircleOutlined, RollbackOutlined, SaveOutlined, StopOutlined } from '@ant-design/icons';
import { Alert, App, Button, Drawer, Form, Input, InputNumber, Modal, Popconfirm, Skeleton, Space, Table, Tabs, Tag, Typography } from 'antd';
import { useState } from 'react';
import { COMPACT_TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useReconciliationActions } from '../../hooks/useReconciliationActions';
import { useReconciliationEditor } from '../../hooks/useReconciliationEditor';
import { RECONCILIATION_STATUS_VIEW, ReconciliationLimits, type Reconciliation, type ReconciliationRow } from '../../models/reconciliationModels';
import { reconciliationService } from '../../services/reconciliationService';
import { reconciliationRowColumns } from './reconciliationColumns';
import { ReconciliationSummaryBar } from './ReconciliationSummaryBar';
import { StatementLinesEditor } from './StatementLinesEditor';

interface ReconciliationDrawerProps {
  readonly reconciliationId: string;
  readonly canChange: boolean;
  readonly onClose: () => void;
  /** The list should refresh (status or figures changed). */
  readonly onChanged: () => void;
}

/** Loads a reconciliation and shows its workspace; remounts after every saved change so the editor starts from the server state. */
export function ReconciliationDrawer({ reconciliationId, canChange, onClose, onChanged }: ReconciliationDrawerProps) {
  const size = useDrawerSize(1100);
  const { state, reload } = useAsyncData((signal) => reconciliationService.get(reconciliationId, signal), [reconciliationId]);
  const refresh = () => { void reload(); onChanged(); };
  if (!state.data) {
    return (
      <Drawer open title="Bank reconciliation" onClose={onClose} size={size} destroyOnHidden>
        {state.phase === 'failed' ? <LoadError error={state.error} onRetry={() => void reload()} /> : <Skeleton active paragraph={{ rows: 10 }} />}
      </Drawer>
    );
  }
  const r = state.data.reconciliation;
  return <ReconciliationWorkbench key={`${r.id}-${r.rowVersion}`} data={state.data} canChange={canChange} size={size} onClose={onClose} onReload={refresh} onCancelled={() => { onChanged(); onClose(); }} />;
}

interface WorkbenchProps {
  readonly data: Reconciliation;
  readonly canChange: boolean;
  readonly size: number | string;
  readonly onClose: () => void;
  readonly onReload: () => void;
  readonly onCancelled: () => void;
}

function ReconciliationWorkbench({ data, canChange, size, onClose, onReload, onCancelled }: WorkbenchProps) {
  const { modal } = App.useApp();
  const editor = useReconciliationEditor(data);
  const ops = useReconciliationActions(data, editor, onReload, onCancelled);
  const summary = data.reconciliation;
  const editable = canChange && summary.status === 'Draft';
  const close = () => (editor.dirty ? modal.confirm({ title: 'Discard unsaved changes?', okText: 'Discard', okButtonProps: { danger: true }, onOk: onClose }) : onClose());
  const title = <Space wrap>{`${data.bankAccountName} · statement ${formatAccountingDate(summary.statementDate)}`}<Tag color={RECONCILIATION_STATUS_VIEW[summary.status].color}>{RECONCILIATION_STATUS_VIEW[summary.status].label}</Tag></Space>;
  return (
    <Drawer open title={title} onClose={close} size={size} destroyOnHidden extra={<WorkbenchActions data={data} editable={editable} canChange={canChange} difference={editor.figures.difference} ops={ops} />}>
      <div className="flex flex-col gap-4">
        <StatementBalanceField editable={editable} value={editor.statementBalance} onChange={editor.setStatementBalance} currencyCode={data.currencyCode} />
        <ReconciliationSummaryBar {...editor.figures} statementBalance={editor.statementBalance} currencyCode={data.currencyCode} />
        {editable && editor.figures.difference !== 0 && <Alert type="warning" showIcon message="Tick the GL rows that appear on the statement until the difference is 0. Complete is possible only then." />}
        <Tabs items={[
          { key: 'rows', label: `Book entries (${data.rows.length})`, children: <RowsTable data={data} editor={editor} editable={editable} /> },
          { key: 'lines', label: `Statement-only lines (${editor.lines.length})`, children: <StatementLinesEditor lines={editor.lines} editable={editable} onChange={editor.setLines} onAdd={editor.addLine} /> },
        ]} />
      </div>
    </Drawer>
  );
}

function StatementBalanceField({ editable, value, onChange, currencyCode }: { readonly editable: boolean; readonly value: number; readonly onChange: (v: number) => void; readonly currencyCode: string }) {
  return (
    <Form layout="inline">
      <Form.Item label="Statement closing balance">
        <InputNumber value={value} disabled={!editable} onChange={(v) => onChange(v ?? 0)} className="w-56" addonAfter={currencyCode} aria-label="Statement closing balance" />
      </Form.Item>
    </Form>
  );
}

/** GL rows up to the statement date not cleared earlier; ticking a row marks it cleared (with the date it cleared on the statement). */
function RowsTable({ data, editor, editable }: { readonly data: Reconciliation; readonly editor: ReturnType<typeof useReconciliationEditor>; readonly editable: boolean }) {
  const columns = reconciliationRowColumns({ ticks: editor.ticks, editable, statementDate: data.reconciliation.statementDate, onClearedDate: editor.setClearedDate });
  const selection = {
    selectedRowKeys: [...editor.ticks.keys()],
    getCheckboxProps: () => ({ disabled: !editable }),
    onSelect: (row: ReconciliationRow, selected: boolean) => editor.toggle([row.glEntryId], selected),
    onSelectAll: (selected: boolean) => editor.toggle(data.rows.map((r) => r.glEntryId), selected),
  };
  return (
    <Table<ReconciliationRow> rowKey="glEntryId" size="small" pagination={false} rowSelection={selection} columns={columns} dataSource={[...data.rows]}
      scroll={{ x: 900, y: COMPACT_TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No uncleared book entries up to the statement date.' }} />
  );
}

interface WorkbenchActionsProps {
  readonly data: Reconciliation;
  readonly editable: boolean;
  readonly canChange: boolean;
  readonly difference: number;
  readonly ops: ReturnType<typeof useReconciliationActions>;
}

function WorkbenchActions({ data, editable, canChange, difference, ops }: WorkbenchActionsProps) {
  const [reopening, setReopening] = useState(false);
  return (
    <Space wrap>
      {editable && <Popconfirm title="Cancel this draft? Its ticks and lines are deleted." onConfirm={ops.cancel}><Button danger icon={<StopOutlined />} disabled={ops.busy}>Cancel draft</Button></Popconfirm>}
      {editable && <Button icon={<SaveOutlined />} onClick={ops.save} loading={ops.busy}>Save</Button>}
      {editable && <Button type="primary" icon={<CheckCircleOutlined />} onClick={() => void ops.complete()} disabled={difference !== 0 || ops.busy}>Complete</Button>}
      {canChange && data.canReopen && <Button icon={<RollbackOutlined />} onClick={() => setReopening(true)} disabled={ops.busy}>Re-open</Button>}
      {reopening && <ReopenDialog busy={ops.busy} onCancel={() => setReopening(false)} onConfirm={(reason) => void ops.reopen(reason).then((ok) => ok && setReopening(false))} />}
    </Space>
  );
}

function ReopenDialog({ busy, onCancel, onConfirm }: { readonly busy: boolean; readonly onCancel: () => void; readonly onConfirm: (reason: string) => void }) {
  const [reason, setReason] = useState('');
  const valid = reason.trim().length >= ReconciliationLimits.reasonMin;
  return (
    <Modal open title="Re-open reconciliation" okText="Re-open" onCancel={onCancel} onOk={() => onConfirm(reason.trim())} okButtonProps={{ disabled: !valid, loading: busy }}>
      <Typography.Paragraph>Re-opening sets the reconciliation back to Draft so ticks can be corrected. Only the latest completed reconciliation can be re-opened; the reason is recorded in the audit log.</Typography.Paragraph>
      <Input.TextArea rows={3} maxLength={ReconciliationLimits.reason} value={reason} onChange={(e) => setReason(e.target.value)} placeholder={`Reason (at least ${ReconciliationLimits.reasonMin} characters)`} aria-label="Reason" />
    </Modal>
  );
}
