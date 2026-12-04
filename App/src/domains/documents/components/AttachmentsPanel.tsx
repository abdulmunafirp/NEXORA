import { DeleteOutlined, DownloadOutlined, InboxOutlined, PaperClipOutlined } from '@ant-design/icons';
import { App, Button, Input, List, Tag, Typography, Upload } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { saveBlob, useAttachments } from '../hooks/useAttachments';
import { canAttach, canRemove } from '../models/attachmentRules';
import { ACCEPTED_EXTENSIONS, formatSize, JOURNAL_OWNER, SCAN_STATUS_VIEW, type AttachedDocument } from '../models/documentModels';
import { documentService } from '../services/documentService';

interface AttachmentsPanelProps {
  readonly journalId: string;
  readonly status: string;
  readonly journalType: string;
}

interface ItemProps {
  readonly document: AttachedDocument;
  readonly removable: boolean;
  readonly onDownload: () => void;
  readonly onRemove: () => void;
}

function AttachmentItem({ document: d, removable, onDownload, onRemove }: ItemProps) {
  const actions = [
    ...(d.scanStatus === 'Clean' ? [<Button key="download" type="link" size="small" icon={<DownloadOutlined />} onClick={onDownload}>Download</Button>] : []),
    ...(removable ? [<Button key="remove" type="link" size="small" danger icon={<DeleteOutlined />} onClick={onRemove}>Remove</Button>] : []),
  ];
  return (
    <List.Item actions={actions}>
      <List.Item.Meta avatar={<PaperClipOutlined />} title={<span>{d.fileName} <Tag color={SCAN_STATUS_VIEW[d.scanStatus].color}>{SCAN_STATUS_VIEW[d.scanStatus].label}</Tag></span>}
        description={`${formatSize(d.sizeBytes)} · ${formatDateTime(d.uploadedAt)}`} />
    </List.Item>
  );
}

/** Removal with a reason (only while the journal is a draft). */
function useRemove(reload: () => Promise<void>) {
  const { modal } = App.useApp();
  const { run } = useAction();
  return (d: AttachedDocument) => {
    let reason = '';
    modal.confirm({
      title: `Remove ${d.fileName}?`, okText: 'Remove', okButtonProps: { danger: true },
      content: <Input.TextArea rows={2} maxLength={500} placeholder="Reason (required)" onChange={(e) => { reason = e.target.value; }} />,
      onOk: () => run(() => documentService.remove(d.id, reason), { success: 'Attachment removed.' }).then(() => void reload()),
    });
  };
}

/** Attachments of a journal or voucher (DocumentManagement.md §2): upload, list with the virus-check status, download, remove. */
export function AttachmentsPanel({ journalId, status, journalType }: AttachmentsPanelProps) {
  const { has } = usePermissions();
  const { state, reload } = useAttachments(journalId);
  const { run } = useAction();
  const [uploading, setUploading] = useState(false);
  const remove = useRemove(reload);
  const download = (d: AttachedDocument) => void run(() => documentService.download(d.id)).then((blob) => blob && saveBlob(blob, d.fileName));
  const upload = (file: File) => {
    setUploading(true);
    void run(() => documentService.upload(JOURNAL_OWNER, journalId, file), { success: `${file.name} attached; it is being checked.` }).finally(() => { setUploading(false); void reload(); });
    return false;
  };
  const removable = canRemove(status, journalType, has);
  return (
    <div className="flex flex-col gap-2">
      <Typography.Title level={5} className="mb-0!">Attachments</Typography.Title>
      {canAttach(status, journalType, has) && (
        <Upload.Dragger accept={ACCEPTED_EXTENSIONS} multiple showUploadList={false} beforeUpload={upload} disabled={uploading}>
          <p className="ant-upload-drag-icon"><InboxOutlined /></p>
          <p>Drop files here or click to browse – PDF, images, Excel, CSV or Word, up to the company's size limit.</p>
        </Upload.Dragger>
      )}
      {state.phase === 'failed' && !state.data ? <LoadError error={state.error} onRetry={() => void reload()} /> : (
        <List size="small" loading={state.phase === 'loading' && !state.data} dataSource={[...(state.data ?? [])]} locale={{ emptyText: 'No attachments.' }}
          renderItem={(d) => <AttachmentItem document={d} removable={removable} onDownload={() => download(d)} onRemove={() => remove(d)} />} />
      )}
    </div>
  );
}
