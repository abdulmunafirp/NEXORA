import { Alert, Button, Descriptions, Drawer, Input, Modal, Space, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { ExceptionLimits, REASON_LABEL, type PostingException } from '../../models/postingExceptionModels';
import { postingExceptionService } from '../../services/postingExceptionService';

function prettyPayload(payload: string): string {
  try {
    return JSON.stringify(JSON.parse(payload), null, 2);
  } catch {
    return payload;
  }
}

/** One exception with its frozen payload; reprocess or discard while it is open. */
export function ExceptionDrawer({ exception, canChange, onClose, onChanged }: { readonly exception: PostingException; readonly canChange: boolean; readonly onClose: () => void; readonly onChanged: () => void }) {
  const size = useDrawerSize(760);
  const { has } = usePermissions();
  const { run, busy } = useAction();
  const [discarding, setDiscarding] = useState(false);
  const open = canChange && exception.status === 'Open';
  const reprocess = () => void run(() => postingExceptionService.reprocess([exception.id])).then((r) => r?.[0] && (r[0].posted ? onChanged() : Modal.warning({ title: 'Not posted', content: r[0].message ?? r[0].reasonCode })));
  const extra = open && (
    <Space>
      {has(AccountsPermissions.postingExceptionDiscard) && <Button danger onClick={() => setDiscarding(true)} disabled={busy}>Discard</Button>}
      {has(AccountsPermissions.postingExceptionReprocess) && <Button type="primary" onClick={reprocess} loading={busy}>Reprocess</Button>}
    </Space>
  );
  return (
    <Drawer open title={`${exception.eventCode} · ${exception.sourceDocumentId}`} onClose={onClose} size={size} destroyOnHidden extra={extra}>
      <div className="flex flex-col gap-4">
        {exception.status === 'Open' && <Alert type="error" showIcon message={REASON_LABEL[exception.reasonCode] ?? exception.reasonCode} description={exception.message} />}
        <Descriptions size="small" bordered column={1} items={[
          { label: 'Document date', children: formatAccountingDate(exception.documentDate) },
          { label: 'Attempts', children: exception.attempts },
          { label: 'Status', children: `${exception.status}${exception.journalNumber ? ` (journal ${exception.journalNumber})` : ''}${exception.discardReason ? ` – ${exception.discardReason}` : ''}` },
          { label: 'Resolved', children: exception.resolvedAt ? `${formatDateTime(exception.resolvedAt)} · ${exception.resolvedByName ?? ''}` : '—' },
        ]} />
        <Typography.Text strong>Event payload</Typography.Text>
        <pre className="max-h-96 overflow-auto rounded bg-gray-50 p-3 text-xs dark:bg-gray-900">{prettyPayload(exception.payload)}</pre>
      </div>
      {discarding && <DiscardDialog exception={exception} onClose={() => setDiscarding(false)} onDiscarded={() => { setDiscarding(false); onChanged(); }} />}
    </Drawer>
  );
}

function DiscardDialog({ exception, onClose, onDiscarded }: { readonly exception: PostingException; readonly onClose: () => void; readonly onDiscarded: () => void }) {
  const [reason, setReason] = useState('');
  const { run, busy } = useAction();
  const discard = () => void run(() => postingExceptionService.discard(exception, reason.trim()), { success: 'Exception discarded; the source module is told.' }).then((r) => r && onDiscarded());
  return (
    <Modal open title="Discard posting exception" okText="Discard" okButtonProps={{ danger: true, loading: busy, disabled: reason.trim().length < ExceptionLimits.discardReasonMin }} onCancel={onClose} onOk={discard}>
      <Typography.Paragraph>The event will not be posted. The source module receives the reason; the exception stays in the history.</Typography.Paragraph>
      <Input.TextArea rows={3} maxLength={ExceptionLimits.discardReason} value={reason} onChange={(e) => setReason(e.target.value)} placeholder={`Reason (at least ${ExceptionLimits.discardReasonMin} characters)`} aria-label="Reason" />
    </Modal>
  );
}
