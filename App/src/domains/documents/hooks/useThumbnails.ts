import { useEffect } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { NO_THUMBNAILS, PENDING_POLL_MS, type Thumbnail } from '../models/documentModels';
import { documentService } from '../services/documentService';

interface ThumbnailRequest {
  /** Undefined: the records carry no images and nothing is loaded. */
  readonly ownerType: string | undefined;
  readonly ownerIds: readonly string[];
  /** The newest image of each record (lists), or every image of a single record. */
  readonly latestOnly: boolean;
  /** Changing it loads the thumbnails again. */
  readonly refreshKey: string;
}

/**
 * Thumbnails of records, loaded in one request and again while an image is still being checked. A failure only leaves the
 * placeholders: pictures never block the list or form they decorate.
 */
export function useThumbnails({ ownerType, ownerIds, latestOnly, refreshKey }: ThumbnailRequest): readonly Thumbnail[] {
  const { state, reload } = useAsyncData(
    (signal) => (ownerType && ownerIds.length > 0 ? documentService.thumbnails(ownerType, ownerIds, latestOnly, signal) : Promise.resolve(NO_THUMBNAILS)),
    [ownerType, ownerIds.join(','), latestOnly, refreshKey],
  );
  const pending = (state.data ?? NO_THUMBNAILS).pendingOwnerIds.length > 0;
  useEffect(() => {
    if (!pending) return undefined;
    const timer = window.setInterval(() => void reload(), PENDING_POLL_MS);
    return () => window.clearInterval(timer);
  }, [pending, reload]);
  return (state.data ?? NO_THUMBNAILS).thumbnails;
}
