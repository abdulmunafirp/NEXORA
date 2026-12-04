import { DeleteOutlined, UploadOutlined } from '@ant-design/icons';
import { App, Button, Popconfirm, Space, Typography, Upload } from 'antd';
import { useState } from 'react';
import { AvatarImage } from '@/shared/components/AvatarImage';
import { useAction } from '@/shared/hooks/useAction';
import { AVATAR_ACCEPT, checkAvatarFile, prepareAvatar } from '../models/avatarImage';
import { bumpAvatarVersion, useAvatarVersion } from '../models/avatarVersion';
import { profileService } from '../services/profileService';

interface AvatarEditorProps {
  readonly userId: string;
  readonly name: string;
}

/** Upload (checked, cropped and resized in the browser) and removal of the own picture; the header follows via the version. */
function useAvatarActions() {
  const { message } = App.useApp();
  const { run, busy } = useAction();
  const [hasPicture, setHasPicture] = useState(true);
  const after = (present: boolean) => (done: boolean | undefined) => {
    if (!done) return;
    setHasPicture(present);
    bumpAvatarVersion();
  };
  const upload = (file: File) => {
    const problem = checkAvatarFile(file);
    if (problem) {
      void message.error(problem);
      return;
    }
    void run(async () => {
      const prepared = await prepareAvatar(file);
      await profileService.setAvatar(prepared.contentType, prepared.data);
      return true;
    }, { success: 'Your profile picture was updated.' }).then(after(true));
  };
  const remove = () => void run(async () => { await profileService.removeAvatar(); return true; }, { success: 'Your profile picture was removed.' }).then(after(false));
  return { upload, remove, busy, hasPicture };
}

/** Upload, preview and remove the own profile picture (next_step.md R2). */
export function AvatarEditor({ userId, name }: AvatarEditorProps) {
  const version = useAvatarVersion();
  const { upload, remove, busy, hasPicture } = useAvatarActions();
  return (
    <div className="mb-6 flex items-center gap-4">
      <AvatarImage size={80} name={name} reloadKey={`${userId}:${version}`} load={(signal) => profileService.avatar(signal)} />
      <div className="flex flex-col gap-2">
        <Space wrap>
          <Upload accept={AVATAR_ACCEPT} showUploadList={false} beforeUpload={(file) => { upload(file); return false; }}>
            <Button icon={<UploadOutlined />} loading={busy}>Upload picture</Button>
          </Upload>
          {hasPicture && (
            <Popconfirm title="Remove your profile picture?" onConfirm={remove}>
              <Button icon={<DeleteOutlined />} disabled={busy}>Remove</Button>
            </Popconfirm>
          )}
        </Space>
        <Typography.Text type="secondary">PNG, JPEG or WebP. The picture is cropped to a square and resized to 256 × 256.</Typography.Text>
      </div>
    </div>
  );
}
