import { CameraOutlined } from '@ant-design/icons';
import { Button, Typography } from 'antd';
import { OwnerAttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';

interface MasterImagesProps {
  readonly ownerType: string;
  /** Undefined while the record is not saved yet. */
  readonly ownerId: string | undefined;
  /** "design" or "category", for the hint. */
  readonly what: string;
  readonly editable: boolean;
  readonly busy: boolean;
  /** Saves the new record and keeps the form open, so that images can be added. */
  readonly onSaveFirst: () => void;
}

/** Images of a design or item category through the Document service; a new record is saved before its first image. */
export function MasterImages({ ownerType, ownerId, what, editable, busy, onSaveFirst }: MasterImagesProps) {
  if (ownerId) return <OwnerAttachmentsPanel ownerType={ownerType} ownerId={ownerId} title="Images" attachable={editable} removable={editable} imagesOnly />;
  if (!editable) return null;
  return (
    <div className="flex flex-col items-start gap-1">
      <Typography.Title level={5} className="mb-0!">Images</Typography.Title>
      <Button type="dashed" icon={<CameraOutlined />} loading={busy} onClick={onSaveFirst}>Add images</Button>
      <Typography.Text type="secondary">The {what} is saved first.</Typography.Text>
    </div>
  );
}
