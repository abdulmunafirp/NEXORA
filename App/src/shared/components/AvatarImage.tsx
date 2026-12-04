import { UserOutlined } from '@ant-design/icons';
import { Avatar, Popover } from 'antd';
import type { ReactNode } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';

interface AvatarImageProps {
  /** Loads the picture (through the HTTP client); null when the user has none. */
  readonly load: (signal: AbortSignal) => Promise<Blob | null>;
  /** Changing it reloads the picture (e.g. user id plus a version bumped after an upload). */
  readonly reloadKey: string;
  /** Name for the initials shown when there is no picture, and for the accessible label. */
  readonly name: string;
  readonly size?: number;
  /** Shown when there is no picture: the name's initials (default) or a generic person icon. */
  readonly placeholder?: 'initials' | 'icon';
  /** Size in px of an enlarged preview shown on hover beside the avatar (only for a real picture); off when omitted. */
  readonly previewSize?: number;
}

/**
 * Hover preview of a picture: a popover anchored beside the avatar with the same image in a square box. The image is
 * scaled to fit (aspect ratio kept, centred); the avatar itself and the surrounding layout are untouched.
 */
function PicturePreview({ src, name, size, children }: { readonly src: string; readonly name: string; readonly size: number; readonly children: ReactNode }) {
  const content = <img src={src} alt={name} className="block rounded-md" style={{ width: size, height: size, objectFit: 'contain' }} />;
  return (
    <Popover content={content} placement="right" mouseEnterDelay={0.15} mouseLeaveDelay={0} destroyOnHidden>
      <span className="inline-flex">{children}</span>
    </Popover>
  );
}

/** The picture as a data: URL (allowed by the Content Security Policy's img-src, unlike blob: URLs). */
function toDataUrl(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error ?? new Error('The picture could not be read.'));
    reader.readAsDataURL(blob);
  });
}

function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part.charAt(0).toUpperCase()).join('');
}

/**
 * A user's profile picture, or a placeholder – their initials or a person icon (next_step.md R2). Load failures fall
 * back to the placeholder.
 */
export function AvatarImage({ load, reloadKey, name, size = 32, placeholder = 'initials', previewSize }: AvatarImageProps) {
  const { state } = useAsyncData(async (signal) => {
    const blob = await load(signal);
    return blob ? toDataUrl(blob) : null;
  }, [reloadKey]);
  const src = state.phase === 'loaded' ? state.data : null;
  if (src) {
    const avatar = <Avatar size={size} src={src} alt={name} />;
    return previewSize ? <PicturePreview src={src} name={name} size={previewSize}>{avatar}</PicturePreview> : avatar;
  }
  const text = placeholder === 'initials' ? initials(name) : '';
  return <Avatar size={size} aria-label={name} {...(text ? {} : { icon: <UserOutlined /> })}>{text}</Avatar>;
}
