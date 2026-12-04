import { useEffect } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { JOURNAL_OWNER, PENDING_POLL_MS } from '../models/documentModels';
import { documentService } from '../services/documentService';

/** Attachments of a journal; refreshed every few seconds while a file is still being checked. */
export function useAttachments(journalId: string) {
  const { state, reload } = useAsyncData((signal) => documentService.list(JOURNAL_OWNER, journalId, signal), [journalId]);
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