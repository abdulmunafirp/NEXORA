import { DeleteOutlined, DownloadOutlined, InboxOutlined, PaperClipOutlined } from '@ant-design/icons';
import { App, Button, Input, List, Tag, Typography, Upload } from 'antd';
import { useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { saveBlob, useAttachments } from '../hooks/useAttachments';
import { useThumbnails } from '../hooks/useThumbnails';
import { canAttach, canRemove } from '../models/attachmentRules';
import { ACCEPTED_EXTENSIONS, formatSize, IMAGE_EXTENSIONS, JOURNAL_OWNER, SCAN_STATUS_VIEW, type AttachedDocument } from '../models/documentModels';
import { documentService } from '../services/documentService';
import { ThumbnailImage } from './ThumbnailImage';

const PREVIEW_SIZE = 96;

interface AttachmentsPanelProps {
  readonly journalId: string;
  readonly status: string;
  readonly journalType: string;
}

interface ItemProps {
  readonly document: AttachedDocument;
  readonly avatar: ReactNode;
  readonly removable: boolean;
  readonly onDownload: () => void;
  readonly onRemove: () => void;
}

function AttachmentItem({ document: d, avatar, removable, onDownload, onRemove }: ItemProps) {
  const actions = [
    ...(d.scanStatus === 'Clean' ? [<Button key="download" type="link" size="small" icon={<DownloadOutlined />} onClick={onDownload}>Download</Button>] : []),
    ...(removable ? [<Button key="remove" type="link" size="small" danger icon={<DeleteOutlined />} onClick={onRemove}>Remove</Button>] : []),
  ];
  return (
    <List.Item actions={actions}>
      <List.Item.Meta avatar={avatar} title={<span>{d.fileName} <Tag color={SCAN_STATUS_VIEW[d.scanStatus].color}>{SCAN_STATUS_VIEW[d.scanStatus].label}</Tag></span>}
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

/** Attachments of a journal or voucher (DocumentManagement.md §2): the journal rules decide attach and remove. */
export function AttachmentsPanel({ journalId, status, journalType }: AttachmentsPanelProps) {
  const { has } = usePermissions();
  return <OwnerAttachmentsPanel ownerType={JOURNAL_OWNER} ownerId={journalId} attachable={canAttach(status, journalType, has)} removable={canRemove(status, journalType, has)} />;
}

interface OwnerAttachmentsPanelProps {
  readonly ownerType: string;
  readonly ownerId: string;
  /** Client copy of the owner's rules; the owning service decides again on every call. */
  readonly attachable: boolean;
  readonly removable: boolean;
  readonly title?: string;
  /** Images only, shown with a preview (the server enforces it for the owner type). */
  readonly imagesOnly?: boolean;
}

function UploadArea({ imagesOnly, uploading, onUpload }: { readonly imagesOnly: boolean; readonly uploading: boolean; readonly onUpload: (file: File) => boolean }) {
  return (
    <Upload.Dragger accept={imagesOnly ? IMAGE_EXTENSIONS : ACCEPTED_EXTENSIONS} multiple showUploadList={false} beforeUpload={onUpload} disabled={uploading}>
      <p className="ant-upload-drag-icon"><InboxOutlined /></p>
      <p>Drop {imagesOnly ? 'images' : 'files'} here or click to browse – {imagesOnly ? 'PNG or JPEG' : 'PDF, images, Excel, CSV or Word'}, up to the company&apos;s size limit.</p>
    </Upload.Dragger>
  );
}

/** What stands before each file: a preview for image owners, a paper clip otherwise. */
function useAvatars(ownerType: string, ownerId: string, documents: readonly AttachedDocument[], imagesOnly: boolean) {
  const refreshKey = documents.map((d) => `${d.id}:${d.scanStatus}`).join(',');
  const thumbnails = useThumbnails({ ownerType: imagesOnly ? ownerType : undefined, ownerIds: [ownerId], latestOnly: false, refreshKey });
  return (d: AttachedDocument) => (imagesOnly
    ? <ThumbnailImage thumbnail={thumbnails.find((t) => t.documentId === d.id)} alt={d.fileName} size={PREVIEW_SIZE} />
    : <PaperClipOutlined />);
}

/** Attachments of any owner (journal, supplier bill): upload, list with the virus-check status, download, remove. */
export function OwnerAttachmentsPanel({ ownerType, ownerId, attachable, removable, title = 'Attachments', imagesOnly = false }: OwnerAttachmentsPanelProps) {
  const { state, reload } = useAttachments(ownerType, ownerId);
  const { run } = useAction();
  const avatarOf = useAvatars(ownerType, ownerId, state.data ?? [], imagesOnly);
  const [uploading, setUploading] = useState(false);
  const remove = useRemove(reload);
  const download = (d: AttachedDocument) => void run(() => documentService.download(d.id)).then((blob) => blob && saveBlob(blob, d.fileName));
  const upload = (file: File) => {
    setUploading(true);
    void run(() => documentService.upload(ownerType, ownerId, file), { success: `${file.name} attached; it is being checked.` }).finally(() => { setUploading(false); void reload(); });
    return false;
  };
  return (
    <div className="flex flex-col gap-2">
      <Typography.Title level={5} className="mb-0!">{title}</Typography.Title>
      {attachable && <UploadArea imagesOnly={imagesOnly} uploading={uploading} onUpload={upload} />}
      {state.phase === 'failed' && !state.data ? <LoadError error={state.error} onRetry={() => void reload()} /> : (
        <List size="small" loading={state.phase === 'loading' && !state.data} dataSource={[...(state.data ?? [])]} locale={{ emptyText: imagesOnly ? 'No images.' : 'No attachments.' }}
          renderItem={(d) => <AttachmentItem document={d} avatar={avatarOf(d)} removable={removable} onDownload={() => download(d)} onRemove={() => remove(d)} />} />
      )}
    </div>
  );
}
