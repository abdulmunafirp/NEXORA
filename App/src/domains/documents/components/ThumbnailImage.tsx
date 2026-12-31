import { PictureOutlined } from '@ant-design/icons';
import { Avatar } from 'antd';
import { thumbnailUrl, type Thumbnail } from '../models/documentModels';

interface ThumbnailImageProps {
  readonly thumbnail: Thumbnail | undefined;
  /** What the picture shows, for screen readers. */
  readonly alt: string;
  readonly size: number;
}

/** A square thumbnail, or a picture placeholder when there is none. */
export function ThumbnailImage({ thumbnail, alt, size }: ThumbnailImageProps) {
  const url = thumbnailUrl(thumbnail);
  return <Avatar shape="square" size={size} icon={<PictureOutlined />} {...(url ? { src: url, alt } : {})} />;
}
