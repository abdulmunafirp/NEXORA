import { useEffect } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { PENDING_POLL_MS } from '../models/documentModels';
import { documentService } from '../services/documentService';

/** Attachments of an owner (journal, supplier bill); refreshed every few seconds while a file is still being checked. */
export function useAttachments(ownerType: string, ownerId: string) {
  const { state, reload } = useAsyncData((signal) => documentService.list(ownerType, ownerId, signal), [ownerType, ownerId]);
  const pending = (state.data ?? []).some((d) => d.scanStatus === 'Pending');
  useEffect(() => {
    if (!pending) return undefined;
    const timer = window.setInterval(() => void reload(), PENDING_POLL_MS);
    return () => window.clearInterval(timer);
  }, [pending, reload]);
  return { state, reload };
}

/** Saves a downloaded blob under its file name. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}